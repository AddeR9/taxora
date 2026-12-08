using Taxora.Domain.Accounting;
using Taxora.Domain.Payments;

namespace Taxora.Application.Accounting;

public enum AccountingEventRegistrationError
{
    None, InvalidRequest, NotAuthorized, NotFound, AlreadyRegistered,
    ReleasedAllocation, RevisionUnavailable, InvalidEvidence, Conflict
}

public sealed record RegisterSettlementEventRequest(Guid OrganizationId, Guid ActorId,
    Guid AllocationId, Guid DocumentRevision, Guid EventId, bool Confirmed);

public sealed record SettlementEventRegistration(RegisterSettlementEventRequest Request,
    DateTimeOffset RegisteredAt);

public sealed record SettlementEventEvidence(Payment Payment, SettlementDocument Document,
    PaymentAllocation Allocation);

public sealed record AccountingEventRegistrationResult(AccountingEventRegistrationError Error,
    AccountingEvent? Event = null);

// Read current evidence and append exactly once within one serializable transaction.
public interface IAccountingEventStore
{
    Task<AccountingEventRegistrationResult> RegisterAsync(SettlementEventRegistration command,
        Func<SettlementEventEvidence, AccountingEvent> create, CancellationToken ct);
}

public sealed class RegisterSettlementEvent(IAccountingEventStore store, TimeProvider clock)
{
    public Task<AccountingEventRegistrationResult> ExecuteAsync(RegisterSettlementEventRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.Confirmed || request.OrganizationId == Guid.Empty || request.ActorId == Guid.Empty ||
            request.AllocationId == Guid.Empty || request.DocumentRevision == Guid.Empty || request.EventId == Guid.Empty)
            return Task.FromResult(new AccountingEventRegistrationResult(AccountingEventRegistrationError.InvalidRequest));
        var now = clock.GetUtcNow();
        if (now == default)
            return Task.FromResult(new AccountingEventRegistrationResult(AccountingEventRegistrationError.InvalidRequest));

        return store.RegisterAsync(new(request, now), evidence => AccountingEvent.FromSettlement(
            request.EventId, evidence.Payment, evidence.Document, evidence.Allocation), ct);
    }
}
