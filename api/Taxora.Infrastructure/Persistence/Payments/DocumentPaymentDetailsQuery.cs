using System.Data;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Data;
using Taxora.Domain.Payments;

namespace Taxora.Infrastructure.Persistence.Payments;

// Read-only curated projection. Internal status enums and outstanding-debt
// assumptions never enter the portal. A suggestion is not a recorded payment.
public sealed record DocumentPaymentDetails(Guid Revision, string Kind, DateOnly? PaymentDate = null,
    decimal? Amount = null, bool CanRegister = false, Guid? EditableAllocationId = null,
    decimal? GrossAmount = null, DateOnly? EarliestPaymentDate = null, DateOnly? LatestPaymentDate = null, Guid? ExpectedBankLinkId = null);

public static class DocumentPaymentDetailsQuery
{
    // Null means not found in the authorized organization; caller authenticates.
    public static async Task<DocumentPaymentDetails?> ReadAsync(TaxoraDb db, Guid organizationId,
        Guid documentId, DateOnly today, CancellationToken ct, bool allowWrites = false)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var doc = await db.AccountingDocuments.AsNoTracking().SingleOrDefaultAsync(d =>
            d.OrganizationId == organizationId && d.Id == documentId && d.ExcludedAt == null, ct);
        if (doc is null) return null;
        var result = await DescribeAsync(db, doc, today, ct, allowWrites);
        await tx.CommitAsync(ct);
        return result;
    }

    private static async Task<DocumentPaymentDetails> DescribeAsync(TaxoraDb db, AccountingDocument doc,
        DateOnly today, CancellationToken ct, bool allowWrites)
    {
        DocumentPaymentDetails Empty() => new(doc.Revision, "none");
        if (doc.Kind is not ("receipt" or "invoice") || doc.Currency != "SEK" ||
            doc.Revision == Guid.Empty || doc.IncomeStatementJson != null ||
            doc.AnalysisState != "sorted" || doc.PostingHintState != "done" ||
            DocumentAssessment.ReadHint(doc) is not { IsTestDocument: false } hint || hint.DocumentKind != doc.Kind ||
            doc.GrossAmount is not decimal gross || gross <= 0m || gross > SekAmount.Maximum || decimal.Round(gross,2) != gross)
            return Empty();

        var eligible = allowWrites && OwnerCategoryPolicy.IsSupported(hint.Category) &&
            OwnerCategoryOverride.Describe(doc) is not null && doc.DocumentDate is DateOnly issue && issue <= today &&
            !await BankFirstPaymentEvidence.Unconverted(db,doc.Id).AnyAsync(ct) &&
            !await db.AccountingEvents.AnyAsync(e => e.OrganizationId == doc.OrganizationId && e.DocumentId == doc.Id, ct);
        DocumentPaymentDetails Writable(DocumentPaymentDetails details, Guid? activeId = null) =>
            details with { CanRegister = activeId is null, EditableAllocationId = activeId, GrossAmount = gross,
                EarliestPaymentDate = doc.DocumentDate, LatestPaymentDate = today };
        var snapshots = await db.SettlementDocuments.AsNoTracking().Where(d =>
            d.OrganizationId == doc.OrganizationId && d.DocumentId == doc.Id).Take(2).ToListAsync(ct);
        var history = await db.PaymentAllocations.AsNoTracking().Where(a =>
            a.OrganizationId == doc.OrganizationId && a.DocumentId == doc.Id).Take(201).ToListAsync(ct);
        if (snapshots.Count == 0 && history.Count == 0)
        {
            // Bank-first confirmation is explicit: the booking date is only a
            // candidate and the owner confirms the actual payment date.
            if (allowWrites && OwnerCategoryPolicy.IsSupported(hint.Category) &&
                OwnerCategoryOverride.Describe(doc) is not null && doc.Status=="needs_review" &&
                doc.PostingJson==null && doc.ReviewedAt==null &&
                !await db.AccountingEvents.AnyAsync(e=>e.OrganizationId==doc.OrganizationId && e.DocumentId==doc.Id,ct))
            {
                var bank = await BankFirstPaymentEvidence.ReadAsync(db,doc,ct);
                if (bank is not null && bank.BookingDate<=today)
                    return Writable(new(doc.Revision,"none",bank.BookingDate,gross,ExpectedBankLinkId:bank.Link.Id));
            }
            // A legacy link is not evidence of a current payment date. Don't offer
            // another suggestion when this document already has a bank-link history.
            if (await db.BankDocumentLinks.AnyAsync(l => l.DocumentId == doc.Id, ct) ||
                await db.AccountingEvents.AnyAsync(e => e.OrganizationId == doc.OrganizationId && e.DocumentId == doc.Id, ct))
                return Empty();
            var proposal = DocumentAssessment.ProposePayment(doc,today);
            var details = proposal is null ? Empty() : new DocumentPaymentDetails(doc.Revision,"suggested",proposal.ProposedPaymentDate,proposal.ProposedAmount);
            return eligible ? Writable(details) : details;
        }

        // Do not display stale, truncated or mixed-revision evidence as confirmed.
        // In particular, undo must not silently restore an AI proposal.
        if (snapshots.Count != 1 || snapshots[0].Revision != doc.Revision ||
            snapshots[0].GrossAmount != gross || snapshots[0].Direction != (int)PaymentDirection.Outgoing ||
            history.Count == 0 || history.Count > 200 || history.Any(a => a.DocumentRevision != doc.Revision))
            return Empty();
        try
        {
            var snapshot = PaymentPersistenceMapper.ToDomain(snapshots[0]);
            var ids = history.Select(a => a.PaymentId).Distinct().ToArray();
            var payments = (await db.Payments.AsNoTracking().Where(p => p.OrganizationId == doc.OrganizationId &&
                ids.Contains(p.Id)).ToListAsync(ct)).ToDictionary(p => p.Id, PaymentPersistenceMapper.ToDomain);
            if (payments.Count != ids.Length || payments.Values.Any(p => p.PaymentDate > today))
                return Empty();
            var allocations = history.Select(a => PaymentPersistenceMapper.ToDomain(a,payments[a.PaymentId],snapshot)).ToArray();
            var result = PaymentStatusPolicy.Assess(snapshot,allocations);
            if (result.Error != PaymentStatusError.None || result.Assessment is not { } assessment)
                return Empty();
            var active = allocations.Where(a => a.IsActive).ToArray();
            var editable = false;
            if (eligible && active.Length <= 1 && allocations.All(a => a.Amount.Value == gross) &&
                ids.Length == allocations.Length && payments.Values.All(p => p.EvidenceId == p.Id && p.Amount.Value == gross))
            {
                var manual = await db.ManualPaymentSources.AsNoTracking().Where(s => s.OrganizationId == doc.OrganizationId &&
                    s.DocumentId == doc.Id).Select(s => new { s.PaymentId, s.DocumentRevision }).ToListAsync(ct);
                editable = manual.Count == ids.Length && manual.All(s => ids.Contains(s.PaymentId) && s.DocumentRevision == doc.Revision) &&
                    !await db.BankSettlementSources.AnyAsync(s => s.OrganizationId == doc.OrganizationId && ids.Contains(s.PaymentId),ct);
            }
            if (assessment.Status == PaymentStatus.Unknown)
                return editable ? Writable(Empty()) : Empty();
            if (assessment.Status != PaymentStatus.Paid) return Empty();
            var dates = active.Select(a => payments[a.PaymentId].PaymentDate).Distinct().ToArray();
            if (dates.Length != 1) return Empty();
            var recorded = new DocumentPaymentDetails(doc.Revision,"recorded",dates[0],assessment.ConfirmedAmount);
            return editable && active.Length == 1 ? Writable(recorded,active[0].Id) : recorded;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or OverflowException)
        { return Empty(); }
    }
}
