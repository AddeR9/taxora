using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Data;
using Taxora.Application.Accounting;
using Taxora.Infrastructure.Persistence.Payments;

namespace Taxora.Infrastructure.Persistence.Accounting;

public sealed class EfTaxiJournalReplacementStore(DbContextOptions<TaxoraDb> options):ITaxiJournalReplacementStore
{
    public async Task<TaxiJournalReversalResult> ReplaceAsync(ReplaceTaxiJournalRequest r,DateTimeOffset now,CancellationToken ct)
    {
        if(!ReplaceTaxiJournal.Valid(r,now)) return new(JournalCorrectionError.InvalidRequest);
        await using var db=new TaxoraDb(options);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            if(!await db.OrganizationMembers.AnyAsync(m=>m.OrganizationId==r.OrganizationId && m.UserId==r.ActorId && m.Role=="owner",ct))
                return new(JournalCorrectionError.NotAuthorized);
            var original=await db.Database.SqlQuery<OriginalRow>($"""
                SELECT s."FiscalYearId",s."FiscalYear",s."Month",s."FeeId",s."SalesAccount",s."FeeAccount",
                    rev."AccountingDate",rev."RegisteredAt"
                FROM "TaxiJournalSettlements" s JOIN "TaxiJournalReversals" rev ON rev."ReservationId"=s."ReservationId"
                WHERE s."OrganizationId"={r.OrganizationId} AND s."ReservationId"={r.ReservationId}
                """).SingleOrDefaultAsync(ct);
            if(original is null) return new(JournalCorrectionError.NotFound);
            if(await db.Database.SqlQuery<bool>($"""
                SELECT EXISTS(SELECT 1 FROM "TaxiJournalReplacements" WHERE "OrganizationId"={r.OrganizationId}
                    AND "ReservationId"={r.ReservationId}) AS "Value"
                """).SingleAsync(ct)) return new(JournalCorrectionError.Conflict);
            var today=DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(now,"Europe/Stockholm").DateTime);
            if(original.FiscalYear!=r.AccountingDate.Year || original.Month!=r.AccountingDate.Month ||
                r.AccountingDate<original.AccountingDate || r.AccountingDate>today || now<original.RegisteredAt ||
                (original.FeeId is null)!=(r.FeeReplacementId is null) ||
                (original.SalesAccount==r.SalesAccount && original.FeeAccount==r.FeeAccount))
                return new(JournalCorrectionError.UnsupportedCorrection);
            var period=await db.FiscalPeriods.AsNoTracking().SingleOrDefaultAsync(p=>p.OrganizationId==r.OrganizationId &&
                p.FiscalYearId==original.FiscalYearId && p.Month==original.Month,ct);
            if(period is null) return new(JournalCorrectionError.NotFound);
            if(period.LockedAt is not null) return new(JournalCorrectionError.PeriodLocked);
            if(period.Revision!=r.ExpectedPeriodRevision) return new(JournalCorrectionError.StaleRevision);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "TaxiJournalReplacements" ("ReservationId","OrganizationId","FiscalYearId","FiscalYear","Month",
                    "PeriodRevision","CollectionReplacementId","FeeReplacementId","PayoutReplacementId","SalesAccount","FeeAccount",
                    "AccountingDate","RegisteredBy","RegisteredAt")
                VALUES ({r.ReservationId},{r.OrganizationId},{original.FiscalYearId},{original.FiscalYear},{original.Month},
                    {r.ExpectedPeriodRevision},{r.CollectionReplacementId},CAST({r.FeeReplacementId} AS uuid),{r.PayoutReplacementId},
                    {r.SalesAccount},CAST({r.FeeAccount} AS varchar),{r.AccountingDate},{r.ActorId},{now.ToUniversalTime()})
                """,ct);
            var ids=new[]{r.CollectionReplacementId,r.PayoutReplacementId}.Concat(r.FeeReplacementId is Guid f?new[]{f}:Array.Empty<Guid>()).ToArray();
            var numbers=await db.Database.SqlQuery<long>($"""
                SELECT "RegistrationNumber" AS "Value" FROM "TaxiJournalReplacementEntries"
                WHERE "OrganizationId"={r.OrganizationId} AND "Id"=ANY({ids}) ORDER BY "RegistrationNumber"
                """).ToListAsync(ct);
            if(numbers.Count!=ids.Length) return new(JournalCorrectionError.Conflict);
            await tx.CommitAsync(ct);
            return new(JournalCorrectionError.None,numbers.AsReadOnly());
        }
        catch(Exception ex) when(PostgresWriteConflict.IsConflict(ex) ||
            ex is PostgresException {SqlState:"23514"} ||
            ex is DbUpdateException {InnerException:PostgresException {SqlState:"23514"}})
        {return new(JournalCorrectionError.Conflict);}
    }
    public sealed class OriginalRow
    {
        public Guid FiscalYearId {get;set;}
        public int FiscalYear {get;set;}
        public int Month {get;set;}
        public Guid? FeeId {get;set;}
        public string SalesAccount {get;set;}="";
        public string? FeeAccount {get;set;}
        public DateOnly AccountingDate {get;set;}
        public DateTimeOffset RegisteredAt {get;set;}
    }
}
