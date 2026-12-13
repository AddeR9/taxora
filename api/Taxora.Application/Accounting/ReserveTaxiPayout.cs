using Taxora.Domain.Accounting;

namespace Taxora.Application.Accounting;

public enum TaxiPayoutReservationError { None, InvalidRequest, NotAuthorized, Conflict, NotFound }
public sealed record ReserveTaxiPayoutRequest(Guid OrganizationId, Guid ActorId, Guid ReservationId,
    Guid PayoutIdentityId, TaxiSettlementCandidate Candidate, Guid TransactionId);
public sealed record ReleaseTaxiPayoutRequest(Guid OrganizationId, Guid ActorId, Guid ReservationId);
public sealed record TaxiPayoutReservationResult(TaxiPayoutReservationError Error, Guid? ReservationId = null);

public interface ITaxiPayoutReservationStore
{
    Task<TaxiPayoutReservationResult> ReserveAsync(ReserveTaxiPayoutRequest request, DateTimeOffset now, CancellationToken ct);
    Task<TaxiPayoutReservationResult> ReleaseAsync(ReleaseTaxiPayoutRequest request, DateTimeOffset now, CancellationToken ct);
}

// Internal use only: the candidate must originate from a trusted provider
// evidence adapter, not an API DTO, AI inference or the monthly report.
// Reservation never registers accounting events, postings or journal rows.
public sealed class ReserveTaxiPayout(ITaxiPayoutReservationStore store, TimeProvider clock)
{
    public static bool Valid(ReserveTaxiPayoutRequest r) =>
        r.OrganizationId!=Guid.Empty && r.ActorId!=Guid.Empty && r.ReservationId!=Guid.Empty &&
        r.PayoutIdentityId!=Guid.Empty && r.TransactionId!=Guid.Empty &&
        r.Candidate?.Report is { } report && r.Candidate.Expectation is { } e &&
        report.Origin.OrganizationId==r.OrganizationId && e.Origin==report.Origin &&
        e.SettlementId==r.PayoutIdentityId && e.EvidenceVerified &&
        e.Amount>0m && Taxora.Api.Accounting.ExpensePostingPolicy.IsValidMoney(e.Amount) &&
        e.Earliest!=default && e.Latest>=e.Earliest && e.Latest.DayNumber-e.Earliest.DayNumber<=31 &&
        !string.IsNullOrWhiteSpace(e.Reference) && e.Reference.Length<=500;

    public Task<TaxiPayoutReservationResult> ExecuteAsync(ReserveTaxiPayoutRequest request,CancellationToken ct) =>
        Valid(request) ? store.ReserveAsync(request,clock.GetUtcNow(),ct) :
            Task.FromResult(new TaxiPayoutReservationResult(TaxiPayoutReservationError.InvalidRequest));
    public Task<TaxiPayoutReservationResult> ReleaseAsync(ReleaseTaxiPayoutRequest request,CancellationToken ct) =>
        request.OrganizationId!=Guid.Empty && request.ActorId!=Guid.Empty && request.ReservationId!=Guid.Empty
            ? store.ReleaseAsync(request,clock.GetUtcNow(),ct)
            : Task.FromResult(new TaxiPayoutReservationResult(TaxiPayoutReservationError.InvalidRequest));
}
