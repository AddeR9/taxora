using Taxora.Domain.Accounting;

namespace Taxora.Application.Accounting;

public enum TaxiJournalRegistrationError { None, InvalidRequest, NotAuthorized, NeedsEvidence, OutsidePilot, Conflict, AlreadyRegistered }
public sealed record RegisterTaxiJournalRequest(TaxiSettlementPreparationRequest Settlement, Guid ExpectedProfileId,
    Guid ExpectedPeriodRevision, bool Confirmed);
public sealed record TaxiJournalRegistrationResult(TaxiJournalRegistrationError Error, IReadOnlyList<long>? RegistrationNumbers = null);
public interface ITaxiJournalRegistrationStore
{
    Task<TaxiJournalRegistrationResult> RegisterAsync(RegisterTaxiJournalRequest request, DateTimeOffset now, CancellationToken ct);
}

// Internal pilot. No controller, scheduled job or AI may construct this
// request from monthly totals; the event facts must come from trusted evidence.
// One platform report/settlement per month, domestic fee only, same open month.
// Owner confirmation is a backend admission fact, not a new portal button.
public sealed class RegisterTaxiJournal(ITaxiJournalRegistrationStore store,TimeProvider clock)
{
    public static bool Valid(RegisterTaxiJournalRequest r) =>
        r is not null && r.Confirmed && r.ExpectedProfileId!=Guid.Empty && r.ExpectedPeriodRevision!=Guid.Empty &&
        r.Settlement is { Report: not null, Collection: not null, Payout: not null } s &&
        s.OrganizationId!=Guid.Empty && s.ActorId!=Guid.Empty && s.ReservationId!=Guid.Empty &&
        s.Report.Origin.OrganizationId==s.OrganizationId;
    public static bool InPilot(TaxiSettlementPreparationRequest s) =>
        s.Report.Provider is TaxiIncomeProvider.Uber or TaxiIncomeProvider.Bolt &&
        TaxiIncomeReportCoveragePolicy.Consistent(s.Report,s.Collection,s.Fee) &&
        s.Collection.OccurredOn.Year==s.Report.Month.Year && s.Collection.OccurredOn.Month==s.Report.Month.Month &&
        s.Payout.OccurredOn.Year==s.Report.Month.Year && s.Payout.OccurredOn.Month==s.Report.Month.Month &&
        s.Collection.Vat>0m &&
        (s.Fee is null || (s.Fee.OccurredOn.Year==s.Report.Month.Year && s.Fee.OccurredOn.Month==s.Report.Month.Month && s.Fee.Vat>0m));
    public Task<TaxiJournalRegistrationResult> ExecuteAsync(RegisterTaxiJournalRequest request,CancellationToken ct) =>
        !Valid(request) ? Task.FromResult(new TaxiJournalRegistrationResult(TaxiJournalRegistrationError.InvalidRequest)) :
        !InPilot(request.Settlement) ? Task.FromResult(new TaxiJournalRegistrationResult(TaxiJournalRegistrationError.OutsidePilot)) :
        store.RegisterAsync(request,clock.GetUtcNow(),ct);
}
