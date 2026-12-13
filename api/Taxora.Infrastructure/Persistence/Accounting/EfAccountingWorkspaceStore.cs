using Taxora.Infrastructure.Persistence.Payments;
using System.Data;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;
using Taxora.Api.Accounting;
using Taxora.Application.Accounting;
using Taxora.Domain.Accounting;

namespace Taxora.Infrastructure.Persistence.Accounting;

public sealed class EfAccountingWorkspaceStore(DbContextOptions<TaxoraDb> options) : IAccountingWorkspaceStore, ICashExpenseProposalStore
{
    public Task<AccountingWorkspaceResult> OpenYearAsync(OpenFiscalYearRequest request, CancellationToken ct) =>
        WriteAsync(request.OrganizationId, request.ActorId, async db =>
        {
            if (await db.FiscalYears.AnyAsync(y => y.OrganizationId == request.OrganizationId &&
                y.Year == request.Year, ct)) return new(AccountingWorkspaceError.AlreadyExists);
            var year = new FiscalYear(request.FiscalYearId, request.OrganizationId, request.Year);
            db.FiscalYears.Add(new FiscalYearRecord { Id = year.Id, OrganizationId = year.OrganizationId, Year = year.Year });
            for (var month = 1; month <= 12; month++)
            {
                var period = year.OpenMonth(month, Guid.NewGuid());
                db.FiscalPeriods.Add(new FiscalPeriodRecord
                {
                    OrganizationId = year.OrganizationId, FiscalYearId = year.Id,
                    Month = month, OpenRevision = period.Revision, Revision = period.Revision
                });
            }
            return new(AccountingWorkspaceError.None, year.Id);
        }, ct);

    public Task<AccountingWorkspaceResult> LockPeriodAsync(LockFiscalPeriodRequest request,
        DateTimeOffset now, CancellationToken ct) =>
        WriteAsync(request.OrganizationId, request.ActorId, async db =>
        {
            var year = await ReadYear(db, request.OrganizationId, request.FiscalYearId, ct);
            var row = await ReadPeriod(db, request.OrganizationId, request.FiscalYearId, request.Month, ct);
            if (year is null || row is null) return new(AccountingWorkspaceError.NotFound);
            var period = AccountingWorkspaceMapper.ToDomain(row, AccountingWorkspaceMapper.ToDomain(year));
            if (period.Revision != request.ExpectedRevision) return new(AccountingWorkspaceError.StaleRevision);
            if (period.IsLocked) return new(AccountingWorkspaceError.PeriodLocked);
            if (await db.Database.SqlQuery<bool>($"""
                SELECT EXISTS(SELECT 1 FROM "TaxiJournalReversals" r WHERE r."OrganizationId"={request.OrganizationId}
                    AND r."FiscalYearId"={request.FiscalYearId} AND r."Month"={request.Month}
                    AND NOT EXISTS(SELECT 1 FROM "TaxiJournalReplacements" p WHERE p."ReservationId"=r."ReservationId")) AS "Value"
                """).SingleAsync(ct)) return new(AccountingWorkspaceError.Conflict);
            // Internal working lock only. No claim that all evidence or statutory
            // closing requirements are complete. Not exposed to portal users.
            var locked = period.Lock(request.ExpectedRevision, request.NewRevision, request.ActorId, now);
            var changed = await db.FiscalPeriods.Where(p => p.OrganizationId == request.OrganizationId &&
                p.FiscalYearId == request.FiscalYearId && p.Month == request.Month &&
                p.Revision == request.ExpectedRevision && p.LockedAt == null)
                .ExecuteUpdateAsync(set => set.SetProperty(p => p.Revision, locked.Revision)
                    .SetProperty(p => p.LockedBy, locked.LockedBy)
                    .SetProperty(p => p.LockedAt, (DateTimeOffset?)AccountingWorkspaceMapper.UtcMicroseconds(now)), ct);
            return changed == 1 ? new(AccountingWorkspaceError.None, request.FiscalYearId, locked.Revision)
                : new(AccountingWorkspaceError.Conflict);
        }, ct);

    public Task<AccountingWorkspaceResult> SaveProposalAsync(SavePostingProposalRequest request,
        DateTimeOffset now, CancellationToken ct) =>
        WriteAsync(request.OrganizationId, request.ActorId, async db =>
        {
            // This rule version is reserved for the derived cash use case.
            if (request.RuleVersion == CashRecognitionPolicy.RuleVersion)
                return new(AccountingWorkspaceError.InvalidProposal);
            var eventRow = await db.AccountingEvents.AsNoTracking().SingleOrDefaultAsync(e =>
                e.OrganizationId == request.OrganizationId && e.Id == request.EventId, ct);
            var year = await ReadYear(db, request.OrganizationId, request.FiscalYearId, ct);
            var row = await ReadPeriod(db, request.OrganizationId, request.FiscalYearId, request.Month, ct);
            if (eventRow is null || year is null || row is null) return new(AccountingWorkspaceError.NotFound);
            if (!await db.PaymentAllocations.AnyAsync(a=>a.OrganizationId==request.OrganizationId &&
                a.Id==eventRow.AllocationId && a.ReleasedAt==null,ct)) return new(AccountingWorkspaceError.InvalidProposal);
            if (await db.PostingProposals.AnyAsync(p => p.OrganizationId == request.OrganizationId &&
                p.EventId == request.EventId, ct)) return new(AccountingWorkspaceError.AlreadyExists);

            var period = AccountingWorkspaceMapper.ToDomain(row, AccountingWorkspaceMapper.ToDomain(year));
            var evidence = AccountingEventPersistenceMapper.ToDomain(eventRow);
            var proposal = new Posting(request.PostingId, evidence, request.AccountingDate,
                request.RuleVersion, request.Lines);
            var error = PeriodPostingPolicy.Check(proposal, period, request.ExpectedRevision);
            if (error != PeriodPostingError.None)
                return new(error switch
                {
                    PeriodPostingError.PeriodLocked => AccountingWorkspaceError.PeriodLocked,
                    PeriodPostingError.StalePeriodRevision => AccountingWorkspaceError.StaleRevision,
                    _ => AccountingWorkspaceError.InvalidProposal
                });
            if (now < eventRow.RegisteredAt) return new(AccountingWorkspaceError.InvalidProposal);
            // Serialize admission against locks and competing proposals by updating
            // the same period row conditionally; no logical revision change.
            var admitted = await db.FiscalPeriods.Where(p => p.OrganizationId == request.OrganizationId &&
                p.FiscalYearId == request.FiscalYearId && p.Month == request.Month &&
                p.Revision == request.ExpectedRevision && p.LockedAt == null)
                .ExecuteUpdateAsync(set => set.SetProperty(p => p.Revision, p => p.Revision), ct);
            if (admitted != 1) return new(AccountingWorkspaceError.Conflict);
            var records = AccountingWorkspaceMapper.ToRecords(proposal.Confirm(request.ActorId, now), period);
            db.PostingProposals.Add(records.Header);
            db.PostingProposalLines.AddRange(records.Lines);
            return new(AccountingWorkspaceError.None, proposal.Id, period.Revision);
        }, ct);

    public Task<AccountingWorkspaceResult> SaveCashExpenseAsync(SaveCashExpenseProposalRequest request,
        DateTimeOffset now, CancellationToken ct) =>
        WriteAsync(request.OrganizationId, request.ActorId, async db =>
        {
            var eventRow = await db.AccountingEvents.AsNoTracking().SingleOrDefaultAsync(e =>
                e.OrganizationId == request.OrganizationId && e.Id == request.EventId, ct);
            var year = await ReadYear(db, request.OrganizationId, request.FiscalYearId, ct);
            var row = await ReadPeriod(db, request.OrganizationId, request.FiscalYearId, request.Month, ct);
            if (eventRow is null || year is null || row is null) return new(AccountingWorkspaceError.NotFound);
            if (row.Revision != request.ExpectedPeriodRevision) return new(AccountingWorkspaceError.StaleRevision);
            if (row.LockedAt != null) return new(AccountingWorkspaceError.PeriodLocked);
            var doc = await db.AccountingDocuments.AsNoTracking().SingleOrDefaultAsync(d =>
                d.OrganizationId == request.OrganizationId && d.Id == eventRow.DocumentId, ct);
            if (doc is null) return new(AccountingWorkspaceError.NotFound);
            if (doc.Revision != request.DocumentRevision || doc.Revision != eventRow.DocumentRevision)
                return new(AccountingWorkspaceError.StaleRevision);
            var hint = DocumentAssessment.ReadHint(doc);
            if (!request.Confirmed || !request.ConfirmedCashMethod || !request.ConfirmedOrdinaryDomesticExpense ||
                !request.ConfirmedNoPriorRecognition || OwnerCategoryOverride.Describe(doc) is null ||
                hint?.ExpenseAccount is not string expenseAccount || doc.GrossAmount is not decimal gross ||
                doc.VatAmount is not decimal vat || DocumentAssessment.Evaluate(doc).Validation?.IsStructurallyValid != true)
                return new(AccountingWorkspaceError.InvalidProposal);

            // One ordinary full recognition per document in this limited path.
            if (await db.AccountingEvents.AnyAsync(e => e.OrganizationId == request.OrganizationId &&
                e.DocumentId == doc.Id && e.Id != eventRow.Id &&
                db.PaymentAllocations.Any(a=>a.OrganizationId==request.OrganizationId && a.Id==e.AllocationId && a.ReleasedAt==null), ct) ||
                await db.PostingProposals.AnyAsync(p => p.OrganizationId == request.OrganizationId &&
                    p.EventId == eventRow.Id, ct))
                return new(AccountingWorkspaceError.AlreadyExists);
            // Legacy bank links are a different source lifecycle. Supplemental
            // links may support this exact payment; released evidence is history.
            if (!await db.ManualPaymentSources.AnyAsync(s => s.OrganizationId == request.OrganizationId &&
                s.PaymentId == eventRow.PaymentId && s.DocumentId == doc.Id && s.DocumentRevision == doc.Revision, ct) ||
                !await db.PaymentAllocations.AnyAsync(a => a.OrganizationId == request.OrganizationId &&
                    a.Id == eventRow.AllocationId && a.ReleasedAt == null, ct) ||
                await BankFirstPaymentEvidence.Unconverted(db,doc.Id).AnyAsync(ct) ||
                await db.BankDocumentLinks.AnyAsync(l=>l.DocumentId==doc.Id && l.ReleasedAt==null &&
                    l.SupplementalPaymentId!=eventRow.PaymentId,ct))
                return new(AccountingWorkspaceError.InvalidProposal);

            var period = AccountingWorkspaceMapper.ToDomain(row, AccountingWorkspaceMapper.ToDomain(year));
            var evidence = AccountingEventPersistenceMapper.ToDomain(eventRow);
            var facts = new CashExpenseFacts(request.OrganizationId, doc.Id, doc.Revision, gross, vat,
                request.DeductibleVat, expenseAccount, request.PaymentAccount,
                request.ConfirmedOrdinaryDomesticExpense, request.ConfirmedNoPriorRecognition);
            var result = CashRecognitionPolicy.ProposeExpense(request.PostingId, evidence, facts, period, request.ExpectedPeriodRevision);
            if (result.Error != CashRecognitionError.None || result.Proposal is not { } proposal || now < eventRow.RegisteredAt)
                return new(AccountingWorkspaceError.InvalidProposal);

            var admitted = await db.FiscalPeriods.Where(p => p.OrganizationId == request.OrganizationId &&
                p.FiscalYearId == request.FiscalYearId && p.Month == request.Month &&
                p.Revision == request.ExpectedPeriodRevision && p.LockedAt == null)
                .ExecuteUpdateAsync(set => set.SetProperty(p => p.Revision, p => p.Revision), ct);
            if (admitted != 1) return new(AccountingWorkspaceError.Conflict);
            var records = AccountingWorkspaceMapper.ToRecords(proposal.Confirm(request.ActorId, now), period);
            db.PostingProposals.Add(records.Header);
            db.PostingProposalLines.AddRange(records.Lines);
            return new(AccountingWorkspaceError.None, proposal.Id, period.Revision);
        }, ct);

    private async Task<AccountingWorkspaceResult> WriteAsync(Guid org, Guid actor,
        Func<TaxoraDb, Task<AccountingWorkspaceResult>> operation, CancellationToken ct)
    {
        await using var db = new TaxoraDb(options);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            if (!await db.OrganizationMembers.AnyAsync(m => m.OrganizationId == org &&
                m.UserId == actor && m.Role == "owner", ct))
                return new(AccountingWorkspaceError.NotAuthorized);
            var result = await operation(db);
            if (result.Error != AccountingWorkspaceError.None) return result;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return result;
        }
        catch (Exception ex) when (PostgresWriteConflict.IsConflict(ex) ||
            ex is Npgsql.PostgresException {SqlState:"23514",ConstraintName:"CK_TaxiReversal_UnresolvedPeriod"})
        { return new(AccountingWorkspaceError.Conflict); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or OverflowException)
        { return new(AccountingWorkspaceError.InvalidProposal); }
    }

    private static Task<FiscalYearRecord?> ReadYear(TaxoraDb db, Guid org, Guid id, CancellationToken ct) =>
        db.FiscalYears.AsNoTracking().SingleOrDefaultAsync(y => y.OrganizationId == org && y.Id == id, ct);
    private static Task<FiscalPeriodRecord?> ReadPeriod(TaxoraDb db, Guid org, Guid id, int month, CancellationToken ct) =>
        db.FiscalPeriods.AsNoTracking().SingleOrDefaultAsync(p => p.OrganizationId == org &&
            p.FiscalYearId == id && p.Month == month, ct);
}
