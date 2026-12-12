using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Accounting;
using Taxora.Api.Data;
using Taxora.Application.Payments;
using Taxora.Domain.Payments;

namespace Taxora.Infrastructure.Persistence.Payments;

// Isolated owner-attested settlement lifecycle. Portal activation still requires
// current-revision coordination, payment status and bank evidence reconciliation.
public sealed class EfManualPaymentStore(DbContextOptions<TaxoraDb> options) : IManualPaymentStore, IManualPaymentUndoStore, IMonthlyPaymentStore
{
    public Task<ManualPaymentResult> RegisterAsync(RegisterManualPaymentRequest request, DateTimeOffset now, CancellationToken ct) =>
        MutateAsync(request.OrganizationId, request.ActorId, request.DocumentId, request.DocumentRevision,
            request.ReplaceAllocationId, request, request.ExpectedEventId, request.ExpectedProposalId, now, ct);

    public Task<ManualPaymentResult> UndoAsync(UndoManualPaymentRequest request, DateTimeOffset now, CancellationToken ct) =>
        MutateAsync(request.OrganizationId, request.ActorId, request.DocumentId, request.DocumentRevision,
            request.AllocationId, null, request.ExpectedEventId, request.ExpectedProposalId, now, ct);

    private async Task<ManualPaymentResult> MutateAsync(Guid organizationId, Guid actorId, Guid documentId,
        Guid revision, Guid? expectedAllocationId, RegisterManualPaymentRequest? registration, Guid? expectedEventId, Guid? expectedProposalId,
        DateTimeOffset now, CancellationToken ct)
    {
        await using var db = new TaxoraDb(options);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            var result = await MutateInTransactionAsync(db, organizationId, actorId, documentId, revision,
                expectedAllocationId, registration, expectedEventId, expectedProposalId, now, ct);
            if (result.Error == ManualPaymentError.None)
            {
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            return result;
        }
        catch (Exception ex) when (PostgresWriteConflict.IsConflict(ex) ||
            ex is DbUpdateException { InnerException: PostgresException { SqlState: "23514", ConstraintName: "CK_BankDocumentLinks_ManualPaymentGuard" } })
        { return new(ManualPaymentError.Conflict); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or OverflowException)
        { return new(ManualPaymentError.UnsupportedEvidence); }
    }

    public async Task<MonthlyPaymentResult> ConfirmAsync(IReadOnlyList<RegisterManualPaymentRequest> requests,
        DateTimeOffset now, CancellationToken ct)
    {
        await using var db = new TaxoraDb(options);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            foreach (var request in requests)
            {
                var result = await MutateInTransactionAsync(db, request.OrganizationId, request.ActorId,
                    request.DocumentId, request.DocumentRevision, null, request, null, null, now, ct);
                if (result.Error != ManualPaymentError.None)
                    return new(result.Error, FailedDocumentId: request.DocumentId);
                await db.SaveChangesAsync(ct);
            }
            await tx.CommitAsync(ct);
            return new(ManualPaymentError.None, requests.Count);
        }
        catch (Exception ex) when (PostgresWriteConflict.IsConflict(ex))
        { return new(ManualPaymentError.Conflict); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or OverflowException)
        { return new(ManualPaymentError.UnsupportedEvidence); }
    }

    internal static async Task<ManualPaymentResult> MutateInTransactionAsync(TaxoraDb db, Guid organizationId,
        Guid actorId, Guid documentId, Guid revision, Guid? expectedAllocationId,
        RegisterManualPaymentRequest? registration, Guid? expectedEventId, Guid? expectedProposalId, DateTimeOffset now, CancellationToken ct)
    {
        if (!await db.OrganizationMembers.AnyAsync(m => m.OrganizationId == organizationId &&
            m.UserId == actorId && m.Role == "owner", ct))
            return new(ManualPaymentError.NotAuthorized);

        var document = await db.AccountingDocuments.AsNoTracking().SingleOrDefaultAsync(d =>
            d.OrganizationId == organizationId && d.Id == documentId, ct);
        if (document is null) return new(ManualPaymentError.NotFound);
        if (document.Revision != revision) return new(ManualPaymentError.SourceChanged);
        // Serialize against all document writes and legacy bank-link insertion.
        // The database trigger protects active manual evidence even from paths
        // that do not use this application service.
        var locked = await db.AccountingDocuments.Where(d => d.OrganizationId == organizationId &&
            d.Id == documentId && d.Revision == revision)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Revision, d => d.Revision), ct);
        if (locked != 1) return new(ManualPaymentError.SourceChanged);

        var hint = DocumentAssessment.ReadHint(document);
        if (document.Kind is not ("receipt" or "invoice") || document.Currency != "SEK" ||
            document.Status != "needs_review" || document.ExcludedAt != null || document.ReviewedAt != null ||
            document.PostingJson != null || document.IncomeStatementJson != null ||
            document.AnalysisState != "sorted" || document.PostingHintState != "done" ||
            document.DocumentDate is not DateOnly date || document.GrossAmount is not decimal gross ||
            hint is null || !OwnerCategoryPolicy.IsSupported(hint.Category) ||
            OwnerCategoryOverride.Describe(document) is null ||
            (registration is not null && (registration.PaymentDate < date || registration.Amount > gross ||
                (registration.ExpectedActiveAllocationIds is null && gross != registration.Amount) ||
                (registration.ExpectedBankLinkId.HasValue && gross != registration.Amount))))
            return new(ManualPaymentError.UnsupportedEvidence);

        BankFirstPaymentEvidence.Candidate? bankFirst = null;
        if (registration?.ExpectedBankLinkId is Guid expectedLink)
        {
            bankFirst = await BankFirstPaymentEvidence.ReadAsync(db,document,ct);
            if (bankFirst is null || bankFirst.Link.Id != expectedLink ||
                Math.Abs(bankFirst.BookingDate.DayNumber - registration.PaymentDate.DayNumber) > RecordedPaymentMatching.ReviewWindowDays || bankFirst.Link.ConfirmedAt > now)
                return new(ManualPaymentError.SourceChanged);
        }
        else if (await BankFirstPaymentEvidence.Unconverted(db,documentId).AnyAsync(ct))
            return new(ManualPaymentError.AlreadyRegistered);

        var snapshots = await db.SettlementDocuments.AsNoTracking().Where(d =>
            d.OrganizationId == organizationId && d.DocumentId == documentId).Take(2).ToListAsync(ct);
        var sources = await db.ManualPaymentSources.AsNoTracking().Where(s =>
            s.OrganizationId == organizationId && s.DocumentId == documentId).ToListAsync(ct);

        if (bankFirst is not null && (snapshots.Count != 0 || sources.Count != 0))
            return new(ManualPaymentError.AlreadyRegistered);

        if (registration is { RequireCurrentProposal: true })
        {
            // Bulk confirmation is not a way to invent or reinstate a payment.
            // Revalidate the exact proposed date and amount inside the write transaction.
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(now,"Europe/Stockholm").DateTime);
            var proposal = DocumentAssessment.ProposePayment(document,today);
            if (snapshots.Count != 0 || sources.Count != 0 || proposal is null ||
                proposal.ProposedPaymentDate != registration.PaymentDate || proposal.ProposedAmount != registration.Amount)
                return new(ManualPaymentError.SourceChanged);
        }

        // Never mix this lifecycle with bank-backed or ambiguous historical settlements.
        if (snapshots.Count > 1 || (snapshots.Count == 1) != (sources.Count > 0) ||
            sources.Any(s => s.DocumentRevision != revision || s.Direction != (int)PaymentDirection.Outgoing))
            return new(ManualPaymentError.AlreadyRegistered);
        var amount = new SekAmount(gross);
        var settlement = snapshots.Count == 0
            ? new SettlementDocument(documentId, organizationId, revision, PaymentDirection.Outgoing, amount)
            : PaymentPersistenceMapper.ToDomain(snapshots[0]);
        if (settlement.Revision != revision || settlement.Direction != PaymentDirection.Outgoing ||
            settlement.GrossAmount.Value != gross)
            return new(ManualPaymentError.SourceChanged);

        var paymentIds = sources.Select(s => s.PaymentId).ToArray();
        var payments = await db.Payments.AsNoTracking().Where(p => p.OrganizationId == organizationId &&
            paymentIds.Contains(p.Id)).ToListAsync(ct);
        var rows = await db.PaymentAllocations.Where(a => a.OrganizationId == organizationId &&
            (a.DocumentId == documentId || paymentIds.Contains(a.PaymentId))).ToListAsync(ct);
        if (payments.Count != sources.Count || rows.Count != sources.Count ||
            rows.Select(r => r.PaymentId).Distinct().Count() != sources.Count ||
            rows.Any(r => r.DocumentId != documentId || r.DocumentRevision != revision || !paymentIds.Contains(r.PaymentId)) ||
            payments.Any(p => p.EvidenceId != p.Id || p.Amount > gross || p.Direction != (int)PaymentDirection.Outgoing) ||
            await db.BankSettlementSources.AnyAsync(s => s.OrganizationId == organizationId && paymentIds.Contains(s.PaymentId), ct))
            return new(ManualPaymentError.UnsupportedEvidence);
        var events = await db.AccountingEvents.AsNoTracking().Where(e => e.OrganizationId == organizationId &&
            (e.DocumentId == documentId || paymentIds.Contains(e.PaymentId)) &&
            db.PaymentAllocations.Any(a=>a.OrganizationId==organizationId && a.Id==e.AllocationId && a.ReleasedAt==null))
            .ToListAsync(ct);
        // Only an explicitly targeted unposted event may be cancelled. Its
        // immutable snapshot remains; the allocation's release is its audit marker.
        var targetEvent = events.SingleOrDefault(e=>e.AllocationId==expectedAllocationId);
        if (targetEvent is not null)
        {
            if (targetEvent.Id != expectedEventId ||
                !await UnpostedEventCorrection.TryCancelAsync(db,targetEvent,expectedProposalId,actorId,now,ct))
                return new(ManualPaymentError.EventRegistered);
        }
        else if (expectedEventId.HasValue || expectedProposalId.HasValue) return new(ManualPaymentError.SourceChanged);
        else if (events.Count != 0 && expectedAllocationId is null && registration?.ExpectedActiveAllocationIds is null)
            return new(ManualPaymentError.EventRegistered);

        var byPayment = payments.ToDictionary(p => p.Id, PaymentPersistenceMapper.ToDomain);
        var history = rows.Select(r => PaymentPersistenceMapper.ToDomain(r, byPayment[r.PaymentId], settlement)).ToList();
        var active = history.Where(a => a.IsActive).ToArray();
        if (history.Any(a => a.Amount.Value != byPayment[a.PaymentId].Amount.Value) ||
            active.Sum(a=>a.Amount.Value)>gross || history.Count>=200 && registration is not null)
            return new(ManualPaymentError.UnsupportedEvidence);
        if (registration?.ExpectedActiveAllocationIds is { } expectedIds &&
            !active.Select(a=>a.Id).ToHashSet().SetEquals(expectedIds))
            return new(ManualPaymentError.SourceChanged);

        if (expectedAllocationId is Guid expected)
        {
            if (active.SingleOrDefault(a=>a.Id==expected) is not { } target)
                return new(ManualPaymentError.SourceChanged);
            // The old bank evidence remains in history, but no longer supports a
            // corrected or undone payment. Both changes commit or roll back together.
            var bankEvidence = db.BankDocumentLinks.Where(l => l.DocumentId == documentId &&
                l.SupplementalPaymentId == target.PaymentId && l.ReleasedAt == null);
            if (await bankEvidence.AnyAsync(l => l.ConfirmedAt > now,ct))
                return new(ManualPaymentError.SourceChanged);
            await bankEvidence.ExecuteUpdateAsync(s => s.SetProperty(l => l.ReleasedAt, (DateTimeOffset?)now)
                    .SetProperty(l => l.ReleasedByUserId, (Guid?)actorId), ct);
            var released = target.Release(actorId, now);
            var row = rows.Single(r => r.Id == released.Id);
            var mapped = PaymentPersistenceMapper.ToRecord(released, byPayment[released.PaymentId], settlement);
            row.ReleasedBy = mapped.ReleasedBy;
            row.ReleasedAt = mapped.ReleasedAt;
            history[history.FindIndex(a => a.Id == released.Id)] = released;
        }
        else if (active.Length != 0 && registration?.ExpectedActiveAllocationIds is null)
            return new(ManualPaymentError.AlreadyRegistered);

        // Undo records a release; original evidence is not deleted or rewritten.
        if (registration is null)
        {
            return new(ManualPaymentError.None);
        }

        if (await db.Payments.AnyAsync(p => p.OrganizationId == organizationId &&
            (p.Id == registration.PaymentId || p.EvidenceId == registration.PaymentId), ct))
            return new(ManualPaymentError.AlreadyRegistered);

        var payment = new Payment(registration.PaymentId, organizationId, registration.PaymentId,
            PaymentDirection.Outgoing, new SekAmount(registration.Amount), registration.PaymentDate);
        var decision = PaymentAllocationPolicy.Confirm(payment, settlement, revision, payment.Amount,
            registration.AllocationId, actorId, now, history);
        if (decision.Error != PaymentAllocationError.None || decision.Allocation is null)
            return new(ManualPaymentError.UnsupportedEvidence);

        db.Payments.Add(PaymentPersistenceMapper.ToRecord(payment));
        if (snapshots.Count == 0) db.SettlementDocuments.Add(PaymentPersistenceMapper.ToRecord(settlement));
        db.PaymentAllocations.Add(PaymentPersistenceMapper.ToRecord(decision.Allocation, payment, settlement));
        db.ManualPaymentSources.Add(new ManualPaymentSourceRecord
        {
            OrganizationId = organizationId, PaymentId = payment.Id, Direction = (int)payment.Direction,
            DocumentId = documentId, DocumentRevision = revision
        });
        if (bankFirst is not null)
        {
            // Save the payment first so the supplemental insert trigger can
            // validate it. All writes still share the outer serializable transaction.
            await db.SaveChangesAsync(ct);
            var prior = bankFirst.Link;
            var changed = await db.BankDocumentLinks.Where(l=>l.Id==prior.Id && l.ReleasedAt==null)
                .ExecuteUpdateAsync(s=>s.SetProperty(l=>l.ReleasedAt,(DateTimeOffset?)now)
                    .SetProperty(l=>l.ReleasedByUserId,(Guid?)actorId),ct);
            if (changed!=1) return new(ManualPaymentError.SourceChanged);
            db.BankDocumentLinks.Add(new BankDocumentLink
            {
                TransactionId=prior.TransactionId, DocumentId=documentId, DocumentRevision=revision,
                ReviewVersion=prior.ReviewVersion, SupplementalPaymentId=payment.Id,
                ConfirmedByUserId=actorId, ConfirmedAt=now
            });
        }
        return new(ManualPaymentError.None, payment.Id, decision.Allocation.Id);
    }
}
