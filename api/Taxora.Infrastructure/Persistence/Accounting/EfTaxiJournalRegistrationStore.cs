using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Data;
using Taxora.Application.Accounting;
using Taxora.Infrastructure.Persistence.Payments;

namespace Taxora.Infrastructure.Persistence.Accounting;

// All reads and the sole journal insert share one serializable transaction.
// SQL independently protects the reservation, identities, period, shared
// sequence and balanced amounts. No fabricated expense/payment allocation.
public sealed class EfTaxiJournalRegistrationStore(DbContextOptions<TaxoraDb> options) : ITaxiJournalRegistrationStore
{
    public async Task<TaxiJournalRegistrationResult> RegisterAsync(RegisterTaxiJournalRequest r,DateTimeOffset now,CancellationToken ct)
    {
        if(!RegisterTaxiJournal.Valid(r) || now==default) return new(TaxiJournalRegistrationError.InvalidRequest);
        if(!RegisterTaxiJournal.InPilot(r.Settlement)) return new(TaxiJournalRegistrationError.OutsidePilot);
        await using var db=new TaxoraDb(options);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            var result=await RegisterWithinTransactionAsync(db,r,now,ct);
            if(result.Error==TaxiJournalRegistrationError.None) await tx.CommitAsync(ct);
            return result;
        }
        catch(Exception ex) when(PostgresWriteConflict.IsConflict(ex) ||
            ex is PostgresException {SqlState:"23514"} ||
            ex is DbUpdateException {InnerException:PostgresException {SqlState:"23514"}})
        {return new(TaxiJournalRegistrationError.Conflict);}
    }

    // Shared internal operation; caller owns the serializable transaction.
    internal static async Task<TaxiJournalRegistrationResult> RegisterWithinTransactionAsync(TaxoraDb db,RegisterTaxiJournalRequest r,DateTimeOffset now,CancellationToken ct)
    {
        if(db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Taxi accounting requires a transaction.");
        if(!RegisterTaxiJournal.Valid(r) || now==default) return new(TaxiJournalRegistrationError.InvalidRequest);
        var s=r.Settlement;
        if(!RegisterTaxiJournal.InPilot(s)) return new(TaxiJournalRegistrationError.OutsidePilot);
        if(!await db.OrganizationMembers.AnyAsync(m=>m.OrganizationId==s.OrganizationId && m.UserId==s.ActorId && m.Role=="owner",ct))
            return new(TaxiJournalRegistrationError.NotAuthorized);
        if(await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM "TaxiJournalSettlements" WHERE "OrganizationId"={s.OrganizationId}
                AND "ReservationId"={s.ReservationId}) AS "Value"
            """).SingleAsync(ct)) return new(TaxiJournalRegistrationError.AlreadyRegistered);
        var preparation=await new PrepareTaxiSettlement(new TransactionReader(db,now)).ExecuteAsync(s,ct);
        if(preparation.State!=TaxiSettlementPreparationState.PreviewReady || preparation.Drafts is null)
            return new(preparation.State switch {
                TaxiSettlementPreparationState.NotAuthorized=>TaxiJournalRegistrationError.NotAuthorized,
                TaxiSettlementPreparationState.NeedsEvidence=>TaxiJournalRegistrationError.NeedsEvidence,
                TaxiSettlementPreparationState.OutsidePilot=>TaxiJournalRegistrationError.OutsidePilot,
                _=>TaxiJournalRegistrationError.Conflict
            });
        var drafts=preparation.Drafts;
        var yr=drafts[0].FiscalYearId;
        if(drafts.Any(d=>d.FiscalYearId!=yr || d.PeriodRevision!=r.ExpectedPeriodRevision))
            return new(TaxiJournalRegistrationError.Conflict);
        var c=s.Collection;var f=s.Fee;var p=s.Payout;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "TaxiJournalSettlements" ("ReservationId","OrganizationId","FiscalYearId","FiscalYear","Month","PeriodRevision",
                "ProfileId","ReportId","SourceRevision","CollectionId","FeeId","PayoutId","CollectionDate","FeeDate","PayoutDate",
                "Gross","OutputVat","Fee","InputVat","NetPayout","SalesAccount","FeeAccount","ClearingAccount","BankAccount","RegisteredBy","RegisteredAt")
            VALUES ({s.ReservationId},{s.OrganizationId},{yr},{s.Report.Month.Year},{s.Report.Month.Month},{r.ExpectedPeriodRevision},
                {r.ExpectedProfileId},{s.Report.Origin.ReportId},{s.Report.Origin.SourceRevision},{c.EventId},CAST({f?.EventId} AS uuid),{p.EventId},
                {c.OccurredOn},CAST({f?.OccurredOn} AS date),{p.OccurredOn},{c.Amount},{c.Vat},{f?.Amount??0m},{f?.Vat??0m},{p.Amount},
                {c.Account},CAST({f?.Account} AS varchar),{c.ClearingAccount},{p.Account},{s.ActorId},{now.ToUniversalTime()})
            """,ct);
        var ids=drafts.Select(d=>d.IdentityId).ToArray();
        var numbers=await db.Database.SqlQuery<long>($"""
            SELECT "RegistrationNumber" AS "Value" FROM "TaxiJournalEntries"
            WHERE "OrganizationId"={s.OrganizationId} AND "Id"=ANY({ids}) ORDER BY "RegistrationNumber"
            """).ToListAsync(ct);
        if(numbers.Count!=drafts.Count) return new(TaxiJournalRegistrationError.Conflict);
        return new(TaxiJournalRegistrationError.None,numbers.AsReadOnly());
    }

    private sealed class TransactionReader(TaxoraDb db,DateTimeOffset now):ITaxiSettlementContextReader
    {
        public Task<TaxiSettlementContextResult> ReadAsync(TaxiSettlementPreparationRequest request,CancellationToken ct) =>
            EfTaxiSettlementContextReader.ReadWithinSnapshotAsync(db,request,now,ct);
    }
}
