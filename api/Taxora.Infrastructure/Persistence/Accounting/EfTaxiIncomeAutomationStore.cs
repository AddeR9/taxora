using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Data;
using Taxora.Application.Accounting;
using Taxora.Domain.Accounting;
using Taxora.Infrastructure.Persistence.Payments;

namespace Taxora.Infrastructure.Persistence.Accounting;

// The whole internal path commits once: stable identities, verified bank
// match/reservation, and definitive journal. A failed stage leaves no new
// reservations or journal numbers. Current API never registers this writer.
public sealed class EfTaxiIncomeAutomationStore(DbContextOptions<TaxoraDb> options):ITaxiIncomeAutomationStore
{
    public async Task<TaxiIncomeProcessingResult> RegisterAsync(VerifiedTaxiIncomeSettlement evidence,DateTimeOffset now,CancellationToken ct)
    {
        if(!RunTaxiIncomeAccounting.ValidEvidence(evidence) || now==default)
            return new(TaxiIncomeDecisionState.InvalidRequest);
        var registration=evidence.Registration;
        var s=registration.Settlement;
        if(!RegisterTaxiJournal.InPilot(s)) return new(TaxiIncomeDecisionState.OutsidePilot);
        await using var db=new TaxoraDb(options);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            if(!await db.OrganizationMembers.AnyAsync(m=>m.OrganizationId==s.OrganizationId && m.UserId==s.ActorId &&
                m.Role=="owner",ct)) return new(TaxiIncomeDecisionState.NotAuthorized);
            // Do not turn a historic withdrawal/replacement into a new sale.
            var prior=await db.Database.SqlQuery<int>($"""
                SELECT CASE WHEN p."ReservationId" IS NOT NULL THEN 3 WHEN r."ReservationId" IS NOT NULL THEN 2 ELSE 1 END AS "Value"
                FROM "TaxiJournalSettlements" t
                LEFT JOIN "TaxiJournalReversals" r ON r."ReservationId"=t."ReservationId"
                LEFT JOIN "TaxiJournalReplacements" p ON p."ReservationId"=t."ReservationId"
                WHERE t."OrganizationId"={s.OrganizationId} AND t."ReportId"={s.Report.Origin.ReportId}
                """).SingleOrDefaultAsync(ct);
            if(prior!=0) return new(prior switch {1=>TaxiIncomeDecisionState.JournalHistory,
                2=>TaxiIncomeDecisionState.ReversalHistory,3=>TaxiIncomeDecisionState.ReplacementHistory,
                _=>TaxiIncomeDecisionState.Conflict});
            // Existing edit/exclude actions change this source's revision or
            // eligibility. Re-check inside the write transaction, not just UI.
            if(!await EfTaxiIncomeIdentityStore.CurrentSource(db,evidence.Identities[0],ct))
                return new(TaxiIncomeDecisionState.HumanHold);
            // The one-settlement pilot refuses other possible source coverage.
            // Admission SQL repeats these checks under the same transaction.
            var candidate=new TaxiSettlementCandidate(s.Report,evidence.PayoutExpectation);
            var match=await new FindTaxiPayouts(new BankSnapshot(db))
                .ExecuteAsync(new(s.OrganizationId,s.ActorId,[candidate]),ct);
            if(match.Error!=TaxiPayoutReadError.None || match.Matches is not {Count:1})
                return new(match.Error==TaxiPayoutReadError.NotAuthorized?TaxiIncomeDecisionState.NotAuthorized:TaxiIncomeDecisionState.BankConflict);
            var selected=match.Matches[0].Match;
            if(selected.State!=TaxiPayoutMatchState.Suggested || selected.TransactionId is not Guid bankId)
                return new(selected.State==TaxiPayoutMatchState.NoMatch?TaxiIncomeDecisionState.BankMatchMissing:TaxiIncomeDecisionState.BankConflict);
            var identityResult=await EfTaxiIncomeIdentityStore.ReserveIdentitiesWithinTransactionAsync(db,
                new(s.OrganizationId,s.ActorId,evidence.Identities),now,ct);
            if(identityResult.Error!=TaxiIncomeIdentityError.None || identityResult.IdentityIds is null ||
                !identityResult.IdentityIds.SequenceEqual(evidence.Identities.Select(i=>i.Id)))
                return new(identityResult.Error==TaxiIncomeIdentityError.NotAuthorized?TaxiIncomeDecisionState.NotAuthorized:
                    identityResult.Error==TaxiIncomeIdentityError.StaleSource?TaxiIncomeDecisionState.HumanHold:TaxiIncomeDecisionState.Conflict);
            var claim=await EfTaxiPayoutReservationStore.ReservePayoutWithinTransactionAsync(db,
                new(s.OrganizationId,s.ActorId,s.ReservationId,s.Payout.EventId,candidate,bankId),now,ct);
            if(claim.Error!=TaxiPayoutReservationError.None || claim.ReservationId!=s.ReservationId)
                return new(TaxiIncomeDecisionState.BankConflict);
            var posted=await EfTaxiJournalRegistrationStore.RegisterWithinTransactionAsync(db,registration,now,ct);
            if(posted.Error!=TaxiJournalRegistrationError.None || posted.RegistrationNumbers is null)
                return new(posted.Error switch
                {
                    TaxiJournalRegistrationError.NotAuthorized=>TaxiIncomeDecisionState.NotAuthorized,
                    TaxiJournalRegistrationError.OutsidePilot=>TaxiIncomeDecisionState.OutsidePilot,
                    TaxiJournalRegistrationError.NeedsEvidence=>TaxiIncomeDecisionState.ProviderEvidenceMissing,
                    TaxiJournalRegistrationError.AlreadyRegistered=>TaxiIncomeDecisionState.JournalHistory,
                    _=>TaxiIncomeDecisionState.Conflict
                });
            await tx.CommitAsync(ct);
            return new(TaxiIncomeDecisionState.Registered,posted.RegistrationNumbers);
        }
        catch(Exception ex) when(PostgresWriteConflict.IsConflict(ex) ||
            ex is PostgresException {SqlState:"23514"} ||
            ex is DbUpdateException {InnerException:PostgresException {SqlState:"23514"}})
        {return new(TaxiIncomeDecisionState.Conflict);}
    }

    private sealed class BankSnapshot(TaxoraDb db):ITaxiPayoutBankSource
    {
        public Task<TaxiPayoutBankResult> ReadAsync(TaxiPayoutBankRequest request,CancellationToken ct)=>
            EfTaxiPayoutBankSource.ReadWithinSnapshotAsync(db,request,ct);
    }
}
