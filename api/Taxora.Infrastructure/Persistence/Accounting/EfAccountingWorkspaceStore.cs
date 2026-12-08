using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Data;
using Taxora.Application.Accounting;
using Taxora.Domain.Accounting;

namespace Taxora.Infrastructure.Persistence.Accounting;

public sealed class EfAccountingWorkspaceStore(DbContextOptions<TaxoraDb> options) : IAccountingWorkspaceStore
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
            var eventRow = await db.AccountingEvents.AsNoTracking().SingleOrDefaultAsync(e =>
                e.OrganizationId == request.OrganizationId && e.Id == request.EventId, ct);
            var year = await ReadYear(db, request.OrganizationId, request.FiscalYearId, ct);
            var row = await ReadPeriod(db, request.OrganizationId, request.FiscalYearId, request.Month, ct);
            if (eventRow is null || year is null || row is null) return new(AccountingWorkspaceError.NotFound);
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
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg && IsConflict(pg))
        { return new(AccountingWorkspaceError.Conflict); }
        catch (PostgresException ex) when (IsConflict(ex))
        { return new(AccountingWorkspaceError.Conflict); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or OverflowException)
        { return new(AccountingWorkspaceError.InvalidProposal); }
    }

    private static Task<FiscalYearRecord?> ReadYear(TaxoraDb db, Guid org, Guid id, CancellationToken ct) =>
        db.FiscalYears.AsNoTracking().SingleOrDefaultAsync(y => y.OrganizationId == org && y.Id == id, ct);
    private static Task<FiscalPeriodRecord?> ReadPeriod(TaxoraDb db, Guid org, Guid id, int month, CancellationToken ct) =>
        db.FiscalPeriods.AsNoTracking().SingleOrDefaultAsync(p => p.OrganizationId == org &&
            p.FiscalYearId == id && p.Month == month, ct);
    private static bool IsConflict(PostgresException ex) => ex.SqlState is "23505" or "40001" or "40P01";
}
