using Taxora.Domain.Accounting;

namespace Taxora.Application.Accounting;

public enum TaxiPayoutEvidenceState { Missing, Released, Conflict, BankEvidenceComplete, NotAuthorized }
public sealed record ReadTaxiPayoutEvidenceRequest(Guid OrganizationId, Guid ActorId, Guid ReservationId);
public sealed record TaxiPayoutEvidenceSnapshot(Guid ReservationId, TaxiIncomeReportOrigin Origin,
    TaxiIncomeProvider Provider, Guid PayoutIdentityId, Guid EvidenceId, TaxiBankCredit Credit,
    TaxiPayoutExpectation Expectation);
public sealed record TaxiPayoutEvidenceResult(TaxiPayoutEvidenceState State, TaxiPayoutEvidenceSnapshot? Snapshot = null);

public interface ITaxiPayoutEvidenceReader
{
    Task<TaxiPayoutEvidenceResult> ReadAsync(ReadTaxiPayoutEvidenceRequest request, CancellationToken ct);
}

// A verified bank credit proves a bank movement, not the underlying fare,
// fee, collection date, tax treatment or that another provider did not
// already report the same sale. Provider evidence remains a separate port.
public sealed record TaxiSettlementPreparationRequest(Guid OrganizationId, Guid ActorId, Guid ReservationId,
    TaxiIncomeReport Report, TaxiIncomeEventFacts Collection, TaxiIncomeEventFacts? Fee, TaxiIncomeEventFacts Payout);

public sealed record TaxiSettlementContext(TaxiPayoutEvidenceSnapshot PayoutEvidence,
    IReadOnlyList<TaxiIncomeIdentity> Identities,
    IReadOnlyList<TaxiIncomePeriodEvidence> Periods);
public enum TaxiSettlementContextState { Missing, Conflict, Ready, NotAuthorized }
public sealed record TaxiSettlementContextResult(TaxiSettlementContextState State, TaxiSettlementContext? Context = null);
public interface ITaxiSettlementContextReader
{
    Task<TaxiSettlementContextResult> ReadAsync(TaxiSettlementPreparationRequest request, CancellationToken ct);
}

// Never an HTTP DTO or permission to write. A future trusted provider
// evidence adapter must construct the independent event facts. The context
// reader rechecks current identities, bank reservation and cash/VAT settings.
public sealed record TaxiIncomeJournalDraft(TaxiIncomeReportOrigin Origin, Guid IdentityId,
    Guid EvidenceId, Guid FiscalYearId, Guid PeriodRevision, TaxiIncomeEventKind Kind,
    DateOnly AccountingDate, string RuleVersion, IReadOnlyList<PostingLine> Lines);
public enum TaxiSettlementPreparationState { NeedsEvidence, Conflict, OutsidePilot, PreviewReady, NotAuthorized }
public sealed record TaxiSettlementPreparationResult(TaxiSettlementPreparationState State,
    IReadOnlyList<TaxiIncomeJournalDraft>? Drafts = null,
    IReadOnlyList<TaxiSettlementMonthBalance>? PeriodBalances = null);

public sealed class PrepareTaxiSettlement(ITaxiSettlementContextReader reader)
{
    public async Task<TaxiSettlementPreparationResult> ExecuteAsync(TaxiSettlementPreparationRequest r,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(r);
        if(r.OrganizationId==Guid.Empty || r.ActorId==Guid.Empty || r.ReservationId==Guid.Empty ||
            r.Report is null || r.Report.Origin.OrganizationId!=r.OrganizationId ||
            r.Collection is null || r.Payout is null)
            return new(TaxiSettlementPreparationState.Conflict);
        var events=new List<TaxiIncomeEventFacts>{r.Collection};
        if(r.Fee is not null) events.Add(r.Fee);
        events.Add(r.Payout);
        if(r.Collection.Kind!=TaxiIncomeEventKind.IntermediaryCollection || r.Payout.Kind!=TaxiIncomeEventKind.Payout ||
            (r.Fee is not null && r.Fee.Kind!=TaxiIncomeEventKind.DomesticFeeOffset) ||
            events.Any(e=>e.Origin!=r.Report.Origin || e.EventId==Guid.Empty || e.EvidenceId==Guid.Empty ||
                e.OccurredOn==default) || events.Select(e=>e.EventId).Distinct().Count()!=events.Count)
            return new(TaxiSettlementPreparationState.Conflict);
        // No cross-year or unsupported tax scenarios in this orchestration pilot.
        if(events.Any(e=>e.OccurredOn.Year!=r.Report.Month.Year))
            return new(TaxiSettlementPreparationState.OutsidePilot);
        if(events.Any(e=>e.TreatmentVerified!=true || e.DistinctEventVerified!=true ||
            e.NoPriorRecognition!=true || e.AccountsVerified!=true))
            return new(TaxiSettlementPreparationState.NeedsEvidence);
        var result=await reader.ReadAsync(r,ct);
        if(result.State!=TaxiSettlementContextState.Ready || result.Context is null)
            return new(result.State switch {
                TaxiSettlementContextState.NotAuthorized=>TaxiSettlementPreparationState.NotAuthorized,
                TaxiSettlementContextState.Conflict=>TaxiSettlementPreparationState.Conflict,
                _=>TaxiSettlementPreparationState.NeedsEvidence
            });
        var c=result.Context;
        var evidence=c.PayoutEvidence;
        if(evidence.ReservationId!=r.ReservationId || evidence.Origin!=r.Report.Origin ||
            evidence.Provider!=r.Report.Provider || evidence.PayoutIdentityId!=r.Payout.EventId ||
            evidence.EvidenceId!=r.Payout.EvidenceId || evidence.Credit.Amount!=r.Payout.Amount ||
            evidence.Credit.BookingDate!=r.Payout.OccurredOn || evidence.Credit.LedgerAccount!=r.Payout.Account ||
            c.Identities.Count!=events.Count)
            return new(TaxiSettlementPreparationState.Conflict);
        var inputs=new List<TaxiSettlementEventInput>();
        foreach(var ev in events)
        {
            var identities=c.Identities.Where(i=>i.Id==ev.EventId).ToArray();
            var periods=c.Periods.Where(p=>p.OrganizationId==r.OrganizationId &&
                p.Year==ev.OccurredOn.Year && p.Month==ev.OccurredOn.Month).ToArray();
            if(identities.Length!=1 || !identities[0].IsValid || identities[0].Origin!=ev.Origin ||
                identities[0].Key.Provider!=r.Report.Provider || identities[0].Key.Kind!=ev.Kind ||
                identities[0].EvidenceId!=ev.EvidenceId || periods.Length!=1)
                return new(TaxiSettlementPreparationState.Conflict);
            // The context reader established the current profile, not the caller.
            inputs.Add(new(ev with {CashMethodVerified=true,YearEndTreatmentVerified=null},periods[0]));
        }
        // All event periods must belong to the same fiscal year, even when
        // their months/revisions differ. Year-end treatment is a separate path.
        if(inputs.Select(i=>i.Period.FiscalYearId).Distinct().Count()!=1)
            return new(TaxiSettlementPreparationState.Conflict);
        // The reservation is already active. The reader revalidated the complete
        // bank-reference window; do not treat it as available to other payouts.
        var credit=evidence.Credit with {Available=true};
        var expected=evidence.Expectation;
        var matches=TaxiPayoutBatchMatching.Find([new(r.Report,expected)],[credit]);
        var plan=TaxiSettlementPlanPolicy.Preview(r.Report,expected,credit,matches,
            inputs[0],r.Fee is null?null:inputs[1],inputs[^1]);
        if(plan.State!=TaxiIncomePreviewState.PreviewReady || plan.Events is null ||
            plan.Events.Count!=inputs.Count)
            return new(plan.State switch {
                TaxiIncomePreviewState.OutsidePilot=>TaxiSettlementPreparationState.OutsidePilot,
                TaxiIncomePreviewState.NeedsEvidence=>TaxiSettlementPreparationState.NeedsEvidence,
                _=>TaxiSettlementPreparationState.Conflict
            });
        var balances=TaxiSettlementPeriodProjection.Project(plan,r.Collection.ClearingAccount);
        if(balances is null) return new(TaxiSettlementPreparationState.Conflict);
        return new(TaxiSettlementPreparationState.PreviewReady,Array.AsReadOnly(inputs.Select((input,i)=>
            new TaxiIncomeJournalDraft(r.Report.Origin,input.Facts.EventId,input.Facts.EvidenceId,
                input.Period.FiscalYearId,input.Period.PeriodRevision,input.Facts.Kind,input.Facts.OccurredOn,
                TaxiIncomeSettlementPolicy.RuleVersion,plan.Events[i].Lines!)).ToArray()),balances);
    }
}
