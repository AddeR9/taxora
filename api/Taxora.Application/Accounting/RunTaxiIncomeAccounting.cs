using Taxora.Domain.Accounting;

namespace Taxora.Application.Accounting;

// This internal port is the trust boundary: never deserialize event facts or
// verification flags from a browser. Current monthly-source implementation
// can only return a blocked decision; a future provider adapter must prove
// individual events, their stable keys, distinct coverage, and treatment.
public enum TaxiIncomeDecisionState
{
    Unavailable, InvalidRequest, NotAuthorized, SourceReview, OverlapReview,
    PaymentPending, ProviderEvidenceMissing, JournalHistory, ReversalHistory,
    ReplacementHistory, LegacyReview, HumanHold, EvidenceReady, AutomationDisabled,
    BankMatchMissing, BankConflict, OutsidePilot, Conflict, Registered
}
public sealed record TaxiIncomeProcessingRequest(Guid OrganizationId,Guid ActorId,
    Guid ReportId,Guid ExpectedSourceRevision,DateOnly Month);
public sealed record VerifiedTaxiIncomeSettlement(RegisterTaxiJournalRequest Registration,
    IReadOnlyList<TaxiIncomeIdentity> Identities,TaxiPayoutExpectation PayoutExpectation);
public sealed record TaxiIncomeEvidenceResult(TaxiIncomeDecisionState State,VerifiedTaxiIncomeSettlement? Evidence=null);
public interface ITaxiIncomeEvidenceSource
{
    Task<TaxiIncomeEvidenceResult> ReadAsync(TaxiIncomeProcessingRequest request,CancellationToken ct);
}
public sealed record TaxiIncomeProcessingResult(TaxiIncomeDecisionState State,IReadOnlyList<long>? RegistrationNumbers=null);
public interface ITaxiIncomeAutomationStore
{
    Task<TaxiIncomeProcessingResult> RegisterAsync(VerifiedTaxiIncomeSettlement evidence,DateTimeOffset now,CancellationToken ct);
}

public static class TaxiIncomeDecisionPolicy
{
    public static TaxiIncomeDecisionState FromReport(TaxiIncomeSource source,bool overlap) => source.History switch
    {
        TaxiIncomeHistory.JournalEntryExists=>TaxiIncomeDecisionState.JournalHistory,
        TaxiIncomeHistory.ReversalExists=>TaxiIncomeDecisionState.ReversalHistory,
        TaxiIncomeHistory.ReplacementExists=>TaxiIncomeDecisionState.ReplacementHistory,
        TaxiIncomeHistory.LegacyOrConflicting=>TaxiIncomeDecisionState.LegacyReview,
        _ when source.Report is null=>TaxiIncomeDecisionState.SourceReview,
        _ when overlap=>TaxiIncomeDecisionState.OverlapReview,
        _ when source.Provider is { } provider && TaxiIncomeSources.IsPlatform(provider)=>TaxiIncomeDecisionState.ProviderEvidenceMissing,
        _=>TaxiIncomeDecisionState.PaymentPending
    };
    public static string OverviewCode(TaxiIncomeSource source,bool overlap) => FromReport(source,overlap) switch
    {
        TaxiIncomeDecisionState.JournalHistory=>"journal_history",
        TaxiIncomeDecisionState.ReversalHistory=>"reversal_history",
        TaxiIncomeDecisionState.ReplacementHistory=>"replacement_history",
        TaxiIncomeDecisionState.LegacyReview=>"legacy_review",
        TaxiIncomeDecisionState.SourceReview=>"source_review",
        TaxiIncomeDecisionState.OverlapReview=>"overlap_review",
        TaxiIncomeDecisionState.ProviderEvidenceMissing=>"provider_evidence_missing",
        _=>"payment_pending"
    };
}

// The currently available sources contain aggregate reports only. This real
// adapter shares the customer decision rules but MUST NOT manufacture Ready.
public sealed class MonthlyTaxiIncomeEvidenceSource(ITaxiIncomeOverviewSource source):ITaxiIncomeEvidenceSource
{
    public async Task<TaxiIncomeEvidenceResult> ReadAsync(TaxiIncomeProcessingRequest r,CancellationToken ct)
    {
        if(!RunTaxiIncomeAccounting.Valid(r)) return new(TaxiIncomeDecisionState.InvalidRequest);
        var result=await source.ReadAsync(new(r.OrganizationId,r.ActorId,r.Month),ct);
        if(result.Error!=TaxiIncomeOverviewError.None) return new(result.Error==TaxiIncomeOverviewError.NotAuthorized
            ?TaxiIncomeDecisionState.NotAuthorized:TaxiIncomeDecisionState.Conflict);
        if(result.Sources is null) return new(TaxiIncomeDecisionState.Conflict);
        var matches=result.Sources.Where(s=>s.ReportId==r.ReportId).ToArray();
        if(matches.Length==0) return new(TaxiIncomeDecisionState.Unavailable);
        if(matches.Length!=1) return new(TaxiIncomeDecisionState.Conflict);
        var item=matches[0];
        if(item.Report is { } report && (report.Origin!=new TaxiIncomeReportOrigin(r.OrganizationId,r.ReportId,r.ExpectedSourceRevision)
            || report.Month!=r.Month || report.Provider!=item.Provider)) return new(TaxiIncomeDecisionState.HumanHold);
        return new(TaxiIncomeDecisionPolicy.FromReport(item,result.Sources.Count>1));
    }
}

// This command accepts source IDs only. The enable flag is supplied by the
// server composition, not the command. No write path is registered in API.
public sealed class RunTaxiIncomeAccounting(ITaxiIncomeEvidenceSource source,ITaxiIncomeAutomationStore store,
    TimeProvider clock,bool automaticRegistrationEnabled=false)
{
    public static bool Valid(TaxiIncomeProcessingRequest r) => r is not null && r.OrganizationId!=Guid.Empty &&
        r.ActorId!=Guid.Empty && r.ReportId!=Guid.Empty && r.ExpectedSourceRevision!=Guid.Empty &&
        r.Month!=default && r.Month.Day==1;

    public static bool ValidEvidence(VerifiedTaxiIncomeSettlement e)
    {
        if(e is null || !RegisterTaxiJournal.Valid(e.Registration) || e.PayoutExpectation is null ||
            e.Identities is null) return false;
        var s=e.Registration.Settlement;
        var events=new List<TaxiIncomeEventFacts>{s.Collection};
        if(s.Fee is not null) events.Add(s.Fee);
        events.Add(s.Payout);
        var p=e.PayoutExpectation;
        if(s.Collection.Kind!=TaxiIncomeEventKind.IntermediaryCollection || s.Payout.Kind!=TaxiIncomeEventKind.Payout ||
            (s.Fee is not null && s.Fee.Kind!=TaxiIncomeEventKind.DomesticFeeOffset) ||
            events.Any(f=>f.Origin!=s.Report.Origin || f.EventId==Guid.Empty || f.EvidenceId==Guid.Empty ||
                f.OccurredOn==default || f.TreatmentVerified!=true || f.DistinctEventVerified!=true ||
                f.NoPriorRecognition!=true || f.AccountsVerified!=true) ||
            events.Select(f=>f.EventId).Distinct().Count()!=events.Count ||
            e.Identities.Count!=events.Count ||
            !ReserveTaxiIncomeIdentities.IsValid(new(s.OrganizationId,s.ActorId,e.Identities)) ||
            e.Identities.Select(i=>i.Key.ProviderAccountKey).Distinct(StringComparer.Ordinal).Count()!=1 ||
            p.Origin!=s.Report.Origin || p.SettlementId!=s.Payout.EventId || p.Amount!=s.Payout.Amount || !p.EvidenceVerified ||
            p.Earliest==default || p.Latest<p.Earliest || p.Latest.DayNumber-p.Earliest.DayNumber>31 ||
            s.Payout.OccurredOn<p.Earliest || s.Payout.OccurredOn>p.Latest ||
            string.IsNullOrWhiteSpace(p.Reference) || p.Reference.Length>500)
            return false;
        return events.All(f=>e.Identities.Count(i=>i.Id==f.EventId && i.Origin==f.Origin &&
            i.EvidenceId==f.EvidenceId && i.Key.Provider==s.Report.Provider && i.Key.Kind==f.Kind)==1);
    }

    public async Task<TaxiIncomeProcessingResult> ExecuteAsync(TaxiIncomeProcessingRequest r,CancellationToken ct)
    {
        if(!Valid(r)) return new(TaxiIncomeDecisionState.InvalidRequest);
        var result=await source.ReadAsync(r,ct);
        if(result.State!=TaxiIncomeDecisionState.EvidenceReady)
            return new(result.State==TaxiIncomeDecisionState.Registered?TaxiIncomeDecisionState.Conflict:result.State);
        if(result.Evidence is not { } e || !ValidEvidence(e)) return new(TaxiIncomeDecisionState.Conflict);
        var s=e.Registration.Settlement;
        if(s.OrganizationId!=r.OrganizationId || s.ActorId!=r.ActorId || s.Report.Month!=r.Month ||
            s.Report.Origin!=new TaxiIncomeReportOrigin(r.OrganizationId,r.ReportId,r.ExpectedSourceRevision))
            return new(TaxiIncomeDecisionState.Conflict);
        if(!RegisterTaxiJournal.InPilot(s)) return new(TaxiIncomeDecisionState.OutsidePilot);
        if(!automaticRegistrationEnabled) return new(TaxiIncomeDecisionState.AutomationDisabled);
        return await store.RegisterAsync(e,clock.GetUtcNow(),ct);
    }
}
