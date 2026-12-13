using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Data;
using Taxora.Application.Accounting;
using Taxora.Domain.Accounting;
using Taxora.Infrastructure.Persistence.Payments;

namespace Taxora.Infrastructure.Persistence.Accounting;

public sealed class EfTaxiPayoutReservationStore(DbContextOptions<TaxoraDb> options) : ITaxiPayoutReservationStore
{
    public async Task<TaxiPayoutReservationResult> ReserveAsync(ReserveTaxiPayoutRequest r, DateTimeOffset now,CancellationToken ct)
    {
        if (!ReserveTaxiPayout.Valid(r) || now==default) return new(TaxiPayoutReservationError.InvalidRequest);
        await using var db=new TaxoraDb(options);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            var result=await ReservePayoutWithinTransactionAsync(db,r,now,ct);
            if(result.Error==TaxiPayoutReservationError.None) await tx.CommitAsync(ct);
            return result;
        }
        catch(Exception ex) when(Conflict(ex)) { return new(TaxiPayoutReservationError.Conflict); }
    }

    // Shared internal operation; caller owns the serializable transaction.
    internal static async Task<TaxiPayoutReservationResult> ReservePayoutWithinTransactionAsync(TaxoraDb db,ReserveTaxiPayoutRequest r,DateTimeOffset now,CancellationToken ct)
    {
        if(db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Taxi accounting requires a transaction.");
        if(!ReserveTaxiPayout.Valid(r) || now==default) return new(TaxiPayoutReservationError.InvalidRequest);
        if (!await Owner(db,r.OrganizationId,r.ActorId,ct)) return new(TaxiPayoutReservationError.NotAuthorized);
        var e=r.Candidate.Expectation;
        var o=e.Origin;
        if (!await db.TaxiIncomeIdentities.AnyAsync(i=>i.Id==r.PayoutIdentityId &&
            i.OrganizationId==r.OrganizationId && i.ReportId==o.ReportId &&
            i.SourceRevision==o.SourceRevision && i.Kind==(int)TaxiIncomeEventKind.Payout &&
            i.Provider==(int)r.Candidate.Report.Provider,ct)) return new(TaxiPayoutReservationError.Conflict);
        // Lock with a write, so concurrent bank review writes cannot both
        // validate stale snapshots. The trigger independently rechecks facts.
        var changed=await db.BankImportTransactions.Where(t=>t.Id==r.TransactionId && t.Amount>0 &&
            db.BankImportBatches.Any(b=>b.Id==t.BatchId && db.BankImportAccounts.Any(a=>
                a.Id==b.AccountId && a.OrganizationId==r.OrganizationId && a.Kind=="business")))
            .ExecuteUpdateAsync(s=>s.SetProperty(t=>t.RowNumber,t=>t.RowNumber),ct);
        if(changed!=1) return new(TaxiPayoutReservationError.Conflict);
        var prior=await db.TaxiPayoutReservations.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==r.ReservationId &&
            x.OrganizationId==r.OrganizationId,ct);
        if(prior is not null)
        {
            if(prior.ReleasedAt!=null || prior.IdentityId!=r.PayoutIdentityId || prior.TransactionId!=r.TransactionId ||
                prior.Amount!=e.Amount || prior.Reference!=e.Reference || prior.Earliest!=e.Earliest || prior.Latest!=e.Latest)
                return new(TaxiPayoutReservationError.Conflict);
            var check=await EfTaxiPayoutEvidenceReader.ReadWithinSnapshotAsync(db,
                new(r.OrganizationId,r.ActorId,prior.Id),ct);
            return check.State==TaxiPayoutEvidenceState.BankEvidenceComplete
                ? new(TaxiPayoutReservationError.None,prior.Id) : new(TaxiPayoutReservationError.Conflict);
        }
        var row=await (from t in db.BankImportTransactions.AsNoTracking()
            join b in db.BankImportBatches.AsNoTracking() on t.BatchId equals b.Id
            join a in db.BankImportAccounts.AsNoTracking() on b.AccountId equals a.Id
            join m in db.BankLedgerMappings.AsNoTracking() on a.Id equals m.BankAccountId
            where t.Id==r.TransactionId && a.OrganizationId==r.OrganizationId && m.OrganizationId==r.OrganizationId
            select new {t.BookingDate,MappingId=m.Id}).SingleOrDefaultAsync(ct);
        if(row is null) return new(TaxiPayoutReservationError.Conflict);
        db.TaxiPayoutReservations.Add(new()
        {
            Id=r.ReservationId,OrganizationId=r.OrganizationId,IdentityId=r.PayoutIdentityId,
            TransactionId=r.TransactionId,MappingId=row.MappingId,Amount=e.Amount,BookingDate=row.BookingDate,
            Earliest=e.Earliest,Latest=e.Latest,Reference=e.Reference,ReservedBy=r.ActorId,ReservedAt=now.ToUniversalTime()
        });
        await db.SaveChangesAsync(ct);
        return new(TaxiPayoutReservationError.None,r.ReservationId);
    }

    public async Task<TaxiPayoutReservationResult> ReleaseAsync(ReleaseTaxiPayoutRequest r,DateTimeOffset now,CancellationToken ct)
    {
        await using var db=new TaxoraDb(options);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            if (!await Owner(db,r.OrganizationId,r.ActorId,ct)) return new(TaxiPayoutReservationError.NotAuthorized);
            var row=await db.TaxiPayoutReservations.AsNoTracking().SingleOrDefaultAsync(x=>
                x.OrganizationId==r.OrganizationId && x.Id==r.ReservationId,ct);
            if(row is null) return new(TaxiPayoutReservationError.NotFound);
            if(row.ReleasedAt is not null) return new(TaxiPayoutReservationError.None,row.Id);
            var changed=await db.TaxiPayoutReservations.Where(x=>x.Id==row.Id && x.OrganizationId==r.OrganizationId && x.ReleasedAt==null)
                .ExecuteUpdateAsync(s=>s.SetProperty(x=>x.ReleasedBy,(Guid?)r.ActorId)
                    .SetProperty(x=>x.ReleasedAt,(DateTimeOffset?)now.ToUniversalTime()),ct);
            if(changed!=1) return new(TaxiPayoutReservationError.Conflict);
            await tx.CommitAsync(ct);
            return new(TaxiPayoutReservationError.None,row.Id);
        }
        catch(Exception ex) when(Conflict(ex)) { return new(TaxiPayoutReservationError.Conflict); }
    }

    private static Task<bool> Owner(TaxoraDb db,Guid org,Guid actor,CancellationToken ct) =>
        db.OrganizationMembers.AsNoTracking().AnyAsync(m=>m.OrganizationId==org && m.UserId==actor && m.Role=="owner",ct);
    private static bool Conflict(Exception ex) => PostgresWriteConflict.IsConflict(ex) ||
        ex is PostgresException {SqlState:"23514"} ||
        ex is DbUpdateException {InnerException:PostgresException {SqlState:"23514"}};
}
