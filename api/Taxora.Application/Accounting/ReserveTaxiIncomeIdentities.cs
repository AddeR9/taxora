using Taxora.Domain.Accounting;

namespace Taxora.Application.Accounting;

public enum TaxiIncomeIdentityError { None, InvalidRequest, NotAuthorized, StaleSource, Conflict }
public sealed record ReserveTaxiIncomeIdentitiesRequest(Guid OrganizationId, Guid ActorId,
    IReadOnlyList<TaxiIncomeIdentity> Identities);
public sealed record TaxiIncomeIdentityResult(TaxiIncomeIdentityError Error,
    IReadOnlyList<Guid>? IdentityIds = null);
public interface ITaxiIncomeIdentityStore
{
    Task<TaxiIncomeIdentityResult> ReserveAsync(ReserveTaxiIncomeIdentitiesRequest request,
        DateTimeOffset now, CancellationToken ct);
}

// Internal identity reservation, not accounting recognition or a bank claim.
// No HTTP endpoint or runtime caller; evidence adapters must establish facts.
public sealed class ReserveTaxiIncomeIdentities(ITaxiIncomeIdentityStore store, TimeProvider clock)
{
    public const int MaxBatch = 100;
    public static bool IsValid(ReserveTaxiIncomeIdentitiesRequest request) =>
        request.OrganizationId != Guid.Empty && request.ActorId != Guid.Empty &&
        request.Identities is { Count: > 0 and <= MaxBatch } &&
        request.Identities.All(i => i is not null && i.IsValid &&
            i.Origin.OrganizationId == request.OrganizationId) &&
        request.Identities.Select(i => i.Id).Distinct().Count() == request.Identities.Count &&
        request.Identities.Select(i => i.Key).Distinct().Count() == request.Identities.Count;

    public Task<TaxiIncomeIdentityResult> ExecuteAsync(ReserveTaxiIncomeIdentitiesRequest request,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return IsValid(request) ? store.ReserveAsync(request, clock.GetUtcNow(), ct) :
            Task.FromResult(new TaxiIncomeIdentityResult(TaxiIncomeIdentityError.InvalidRequest));
    }
}
