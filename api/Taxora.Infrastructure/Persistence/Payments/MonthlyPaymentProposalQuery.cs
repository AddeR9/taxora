using System.Data;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Payments;

public sealed record MonthlyPaymentProposal(Guid DocumentId, Guid Revision, string Name,
    DateOnly PaymentDate, decimal Amount);
public sealed record MonthlyPaymentProposals(bool Available, IReadOnlyList<MonthlyPaymentProposal> Items);

public static class MonthlyPaymentProposalQuery
{
    // Payment month, NOT the legacy document folder. Whole tenant-scoped bounded
    // snapshot; never silently truncate and claim the list is complete.
    public static async Task<MonthlyPaymentProposals> ReadAsync(TaxoraDb db, Guid organizationId,
        DateOnly month, DateOnly today, CancellationToken ct)
    {
        if (month == default || month.Day != 1 || month > today || month.Year == 9999)
            return new(false,[]);
        var end = month.AddMonths(1);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        var documents = await db.AccountingDocuments.AsNoTracking().Where(d =>
            d.OrganizationId == organizationId && d.ExcludedAt == null && d.Status == "needs_review" &&
            d.AnalysisState == "sorted" && d.PostingHintState == "done" &&
            (d.Kind == "receipt" || d.Kind == "invoice") && d.Currency == "SEK" &&
            d.DocumentDate != null && d.DocumentDate < end && d.PostingHintsJson != null &&
            !db.BankDocumentLinks.Any(l => l.DocumentId == d.Id) &&
            !db.SettlementDocuments.Any(s => s.OrganizationId == organizationId && s.DocumentId == d.Id) &&
            !db.ManualPaymentSources.Any(s => s.OrganizationId == organizationId && s.DocumentId == d.Id) &&
            !db.PaymentAllocations.Any(a => a.OrganizationId == organizationId && a.DocumentId == d.Id) &&
            !db.AccountingEvents.Any(e => e.OrganizationId == organizationId && e.DocumentId == d.Id))
            .OrderBy(d => d.Id).Take(5001).ToListAsync(ct);
        if (documents.Count > 5000) return new(false,[]);
        var items = new List<MonthlyPaymentProposal>();
        foreach (var doc in documents)
        {
            if (!OwnerCategoryPolicy.IsSupported(DocumentAssessment.ReadHint(doc)?.Category)) continue;
            var proposal = DocumentAssessment.ProposePayment(doc,today);
            if (proposal is null || proposal.ProposedPaymentDate < month || proposal.ProposedPaymentDate >= end) continue;
            items.Add(new(doc.Id,doc.Revision,doc.Supplier ?? doc.FileName,proposal.ProposedPaymentDate,proposal.ProposedAmount));
            if (items.Count > 200) return new(false,[]);
        }
        await tx.CommitAsync(ct);
        return new(true,items.OrderBy(i => i.PaymentDate).ThenBy(i => i.DocumentId).ToArray());
    }
}
