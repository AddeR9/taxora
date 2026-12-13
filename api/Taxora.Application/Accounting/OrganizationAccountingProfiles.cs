using Taxora.Domain.Accounting;

namespace Taxora.Application.Accounting;

public enum AccountingProfileError { None, InvalidRequest, NotAuthorized, NotFound, StaleRevision, PeriodUnavailable, Conflict }
public sealed record AccountingProfileResult(AccountingProfileError Error, OrganizationAccountingProfile? Profile = null);
public sealed record GetAccountingProfileRequest(Guid OrganizationId, Guid ActorId, Guid FiscalYearId);
public sealed record SaveAccountingProfileRequest(Guid OrganizationId, Guid ActorId, Guid FiscalYearId,
    Guid ProfileId, Guid? ExpectedProfileId, OrganizationAccountingSettings Settings, bool Attested);

public interface IOrganizationAccountingProfileStore
{
    Task<AccountingProfileResult> ReadAsync(GetAccountingProfileRequest request, CancellationToken ct);
    Task<AccountingProfileResult> SaveAsync(SaveAccountingProfileRequest request, DateTimeOffset now, CancellationToken ct);
}

// Internal use cases; not wired to HTTP or onboarding yet. Attestation is a
// company-level setting, not a per-document confirmation.
public sealed class OrganizationAccountingProfiles(IOrganizationAccountingProfileStore store, TimeProvider clock)
{
    public Task<AccountingProfileResult> ReadAsync(GetAccountingProfileRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ValidScope(request.OrganizationId,request.ActorId,request.FiscalYearId)
            ? store.ReadAsync(request,ct) : Invalid();
    }

    public Task<AccountingProfileResult> SaveAsync(SaveAccountingProfileRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.GetUtcNow();
        return ValidScope(request.OrganizationId,request.ActorId,request.FiscalYearId) &&
            request.ProfileId != Guid.Empty && request.ExpectedProfileId != Guid.Empty &&
            request.ProfileId != request.ExpectedProfileId && request.Settings is { IsValid: true } &&
            request.Attested && now != default ? store.SaveAsync(request,now,ct) : Invalid();
    }

    private static bool ValidScope(Guid org,Guid actor,Guid year) =>
        org != Guid.Empty && actor != Guid.Empty && year != Guid.Empty;
    private static Task<AccountingProfileResult> Invalid() =>
        Task.FromResult(new AccountingProfileResult(AccountingProfileError.InvalidRequest));
}
