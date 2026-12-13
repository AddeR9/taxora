using System.Data;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;
using Taxora.Application.Accounting;
using Taxora.Domain.Accounting;

namespace Taxora.Infrastructure.Persistence.Accounting;

// One consistent read snapshot. Neither a reservation nor a verified bank
// movement proves the underlying fare, fee or prior recognition.
public sealed class EfTaxiPayoutEvidenceReader(DbContextOptions<TaxoraDb> options) : ITaxiPayoutEvidenceReader
{
    public async Task<TaxiPayoutEvidenceResult> ReadAsync(ReadTaxiPayoutEvidenceRequest r,CancellationToken ct)
    {
        if(r.OrganizationId==Guid.Empty || r.ActorId==Guid.Empty || r.ReservationId==Guid.Empty)
            return new(TaxiPayoutEvidenceState.Conflict);
        await using var db=new TaxoraDb(options);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        if(!await Member(db,r.OrganizationId,r.ActorId,ct)) return new(TaxiPayoutEvidenceState.NotAuthorized);
        return await ReadWithinSnapshotAsync(db,r,ct);
    }

    internal static Task<bool> Member(TaxoraDb db,Guid org,Guid actor,CancellationToken ct) =>
        db.OrganizationMembers.AsNoTracking().AnyAsync(m=>m.OrganizationId==org && m.UserId==actor &&
            (m.Role=="owner" || m.Role=="admin" || m.Role=="viewer"),ct);

    internal static TaxiIncomeIdentity ToIdentity(TaxiIncomeIdentityRecord row) =>
        new(row.Id,new(row.OrganizationId,row.ReportId,row.SourceRevision),
            new((TaxiIncomeProvider)row.Provider,row.ProviderAccountKey,(TaxiIncomeEventKind)row.Kind,row.ExternalEventKey),row.EvidenceId);

    internal static async Task<TaxiPayoutEvidenceResult> ReadWithinSnapshotAsync(TaxoraDb db,
        ReadTaxiPayoutEvidenceRequest r,CancellationToken ct)
    {
        var org=r.OrganizationId;
        var claim=await db.TaxiPayoutReservations.AsNoTracking().SingleOrDefaultAsync(x=>x.OrganizationId==org &&
            x.Id==r.ReservationId,ct);
        if(claim is null) return new(TaxiPayoutEvidenceState.Missing);
        if(claim.ReleasedAt is not null) return new(TaxiPayoutEvidenceState.Released);
        // A registered settlement (including a later reversal) has permanently
        // consumed this reservation. Never return it as reusable evidence.
        if(await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM "TaxiJournalSettlements" WHERE "OrganizationId"={org}
                AND "ReservationId"={r.ReservationId}) AS "Value"
            """).SingleAsync(ct)) return new(TaxiPayoutEvidenceState.Conflict);
        var stored=await db.TaxiIncomeIdentities.AsNoTracking().SingleOrDefaultAsync(i=>i.OrganizationId==org &&
            i.Id==claim.IdentityId && i.Kind==(int)TaxiIncomeEventKind.Payout,ct);
        if(stored is null) return new(TaxiPayoutEvidenceState.Conflict);
        var identity=ToIdentity(stored);
        if(!identity.IsValid || !await EfTaxiIncomeIdentityStore.CurrentSource(db,identity,ct))
            return new(TaxiPayoutEvidenceState.Conflict);
        // Re-read the full matching window. A later overlapping bank import
        // can make an earlier reservation ambiguous; never ignore that.
        var rows=await (from t in db.BankImportTransactions.AsNoTracking()
            join b in db.BankImportBatches.AsNoTracking() on t.BatchId equals b.Id
            join a in db.BankImportAccounts.AsNoTracking() on b.AccountId equals a.Id
            where a.OrganizationId==org && a.Kind=="business" && t.Amount==claim.Amount &&
                t.BookingDate>=claim.Earliest && t.BookingDate<=claim.Latest &&
                EF.Functions.Collate(t.Description,"C")==claim.Reference
            select new {Transaction=t,Account=a}).Take(2).ToListAsync(ct);
        if(rows.Count!=1 || rows[0].Transaction.Id!=claim.TransactionId ||
            rows[0].Transaction.BookingDate!=claim.BookingDate)
            return new(TaxiPayoutEvidenceState.Conflict);
        var mapping=await db.BankLedgerMappings.AsNoTracking().SingleOrDefaultAsync(m=>m.OrganizationId==org &&
            m.Id==claim.MappingId && m.BankAccountId==rows[0].Account.Id,ct);
        if(mapping is null || !TaxiIncomeSettlementPolicy.IsBankLedgerAccount(mapping.LedgerAccount) ||
            await db.BankTransactionReviews.AnyAsync(x=>x.TransactionId==claim.TransactionId,ct) ||
            await db.BankDocumentLinks.AnyAsync(x=>x.TransactionId==claim.TransactionId && x.ReleasedAt==null,ct) ||
            await db.BankSettlementSources.AnyAsync(x=>x.TransactionId==claim.TransactionId,ct))
            return new(TaxiPayoutEvidenceState.Conflict);
        return new(TaxiPayoutEvidenceState.BankEvidenceComplete,new(claim.Id,identity.Origin,identity.Key.Provider,
            identity.Id,identity.EvidenceId,new(org,claim.TransactionId,rows[0].Account.Id,claim.Amount,
                claim.BookingDate,claim.Reference,false,true,mapping.LedgerAccount),
            new(identity.Origin,identity.Id,claim.Amount,claim.Earliest,claim.Latest,claim.Reference,true)));
    }
}

public sealed class EfTaxiSettlementContextReader(DbContextOptions<TaxoraDb> options,TimeProvider clock) : ITaxiSettlementContextReader
{
    public async Task<TaxiSettlementContextResult> ReadAsync(TaxiSettlementPreparationRequest r,CancellationToken ct)
    {
        await using var db=new TaxoraDb(options);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        return await ReadWithinSnapshotAsync(db,r,clock.GetUtcNow(),ct);
    }

    internal static async Task<TaxiSettlementContextResult> ReadWithinSnapshotAsync(TaxoraDb db,
        TaxiSettlementPreparationRequest r,DateTimeOffset now,CancellationToken ct)
    {
        var org=r.OrganizationId;
        if(!await EfTaxiPayoutEvidenceReader.Member(db,org,r.ActorId,ct)) return new(TaxiSettlementContextState.NotAuthorized);
        var bank=await EfTaxiPayoutEvidenceReader.ReadWithinSnapshotAsync(db,new(org,r.ActorId,r.ReservationId),ct);
        if(bank.State!=TaxiPayoutEvidenceState.BankEvidenceComplete || bank.Snapshot is null)
            return new(bank.State==TaxiPayoutEvidenceState.Conflict ? TaxiSettlementContextState.Conflict : TaxiSettlementContextState.Missing);
        var facts=new List<TaxiIncomeEventFacts>{r.Collection,r.Payout};
        if(r.Fee is not null) facts.Add(r.Fee);
        var ids=facts.Select(f=>f.EventId).ToArray();
        var rows=await db.TaxiIncomeIdentities.AsNoTracking().Where(i=>i.OrganizationId==org &&
            ids.Contains(i.Id)).ToListAsync(ct);
        var identities=rows.Select(EfTaxiPayoutEvidenceReader.ToIdentity).ToArray();
        if(identities.Length!=facts.Count || identities.Any(i=>!i.IsValid || i.Origin!=r.Report.Origin ||
            i.Key.Provider!=r.Report.Provider))
            return new(TaxiSettlementContextState.Conflict);
        // Legacy journal recognition, even if subsequently reversed, is not
        // silently replaced by the new preview path.
        var reportId=r.Report.Origin.ReportId;
        if(await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM "TaxiJournalSettlements" WHERE "OrganizationId"={org} AND "ReportId"={reportId}) AS "Value"
            """).SingleAsync(ct) || await db.JournalEntries.AnyAsync(j=>j.OrganizationId==org && j.DocumentId==reportId,ct) ||
            await db.AccountingDocuments.AnyAsync(d=>d.OrganizationId==org && d.Id==reportId &&
                (d.PostingJson!=null || d.ReviewedAt!=null),ct) ||
            await db.MonthlyReports.AnyAsync(d=>d.OrganizationId==org && d.Id==reportId &&
                (d.SalesPostingJson!=null || d.SalesPostingHistoryJson!=null),ct))
            return new(TaxiSettlementContextState.Conflict);
        var today=DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(now,"Europe/Stockholm").DateTime);
        if(facts.Any(f=>f.OccurredOn>today || f.OccurredOn.Year!=r.Report.Month.Year))
            return new(TaxiSettlementContextState.Conflict);
        var year=await db.FiscalYears.AsNoTracking().SingleOrDefaultAsync(y=>y.OrganizationId==org &&
            y.Year==r.Report.Month.Year,ct);
        if(year is null) return new(TaxiSettlementContextState.Missing);
        var profile=await db.OrganizationAccountingProfiles.AsNoTracking().Where(p=>p.OrganizationId==org &&
            p.FiscalYearId==year.Id).OrderByDescending(p=>p.Version).FirstOrDefaultAsync(ct);
        if(profile is null || profile.AttestedAt>now || profile.Method!=(int)AccountingMethod.Cash ||
            profile.VatRegistration!=(int)VatRegistration.Registered)
            return new(TaxiSettlementContextState.Missing);
        var months=facts.Select(f=>f.OccurredOn.Month).Distinct().ToArray();
        var periods=await db.FiscalPeriods.AsNoTracking().Where(p=>p.OrganizationId==org &&
            p.FiscalYearId==year.Id && months.Contains(p.Month)).ToListAsync(ct);
        if(periods.Count!=months.Length) return new(TaxiSettlementContextState.Missing);
        return new(TaxiSettlementContextState.Ready,new(bank.Snapshot,Array.AsReadOnly(identities),
            Array.AsReadOnly(periods.Select(p=>new TaxiIncomePeriodEvidence(org,year.Id,p.Revision,year.Year,
                p.Month,p.LockedAt==null)).ToArray())));
    }
}
