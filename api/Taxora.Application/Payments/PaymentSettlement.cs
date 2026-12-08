using Taxora.Domain.Payments;

namespace Taxora.Application.Payments;

public enum SettlementWriteError
{
    None, InvalidRequest, NotAuthorized, NotFound, RevisionUnavailable,
    Rejected, Conflict, AlreadyReleased, InvalidHistory, EventRegistered
}

public sealed record SettlementWriteResult(SettlementWriteError Error,
    PaymentAllocationError? DomainError = null);

public sealed record ConfirmSettlementRequest(Guid OrganizationId, Guid ActorId,
    Guid PaymentId, Guid DocumentId, Guid DocumentRevision, Guid AllocationId,
    decimal Amount, bool Confirmed);

public sealed record SettlementConfirmation(Guid OrganizationId, Guid ActorId,
    Guid PaymentId, Guid DocumentId, Guid DocumentRevision, Guid AllocationId,
    SekAmount Amount, DateTimeOffset ConfirmedAt);

public sealed record ReleaseSettlementRequest(Guid OrganizationId, Guid ActorId,
    Guid AllocationId, bool Confirmed);

public sealed record SettlementRelease(Guid OrganizationId, Guid ActorId,
    Guid AllocationId, DateTimeOffset ReleasedAt);

public sealed record SettlementSnapshot(Payment Payment, SettlementDocument Document,
    IReadOnlyCollection<PaymentAllocation> History);

// All reads, authorization, decisions and writes for each operation must share
// one serializable transaction. Callbacks are pure and perform no external I/O.
// Only already-established payment evidence and document snapshots are accepted.
// Not a live source ingestion or ledger interface.
public interface IPaymentSettlementStore
{
    Task<SettlementWriteResult> ConfirmAsync(SettlementConfirmation command,
        Func<SettlementSnapshot, PaymentAllocationResult> decide, CancellationToken ct);
    Task<SettlementWriteResult> ReleaseAsync(SettlementRelease command,
        Func<PaymentAllocation, PaymentAllocation> release, CancellationToken ct);
}

public sealed class ConfirmPaymentAllocation(IPaymentSettlementStore store, TimeProvider clock)
{
    public Task<SettlementWriteResult> ExecuteAsync(ConfirmSettlementRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.Confirmed || request.OrganizationId == Guid.Empty || request.ActorId == Guid.Empty ||
            request.PaymentId == Guid.Empty || request.DocumentId == Guid.Empty ||
            request.DocumentRevision == Guid.Empty || request.AllocationId == Guid.Empty)
            return Task.FromResult(new SettlementWriteResult(SettlementWriteError.InvalidRequest));

        SekAmount amount;
        try { amount = new SekAmount(request.Amount); }
        catch (ArgumentOutOfRangeException)
        { return Task.FromResult(new SettlementWriteResult(SettlementWriteError.InvalidRequest)); }

        var now = clock.GetUtcNow();
        if (now == default)
            return Task.FromResult(new SettlementWriteResult(SettlementWriteError.InvalidRequest));

        var command = new SettlementConfirmation(request.OrganizationId, request.ActorId,
            request.PaymentId, request.DocumentId, request.DocumentRevision, request.AllocationId,
            amount, now);

        return store.ConfirmAsync(command, snapshot => PaymentAllocationPolicy.Confirm(
            snapshot.Payment, snapshot.Document, command.DocumentRevision, command.Amount,
            command.AllocationId, command.ActorId, command.ConfirmedAt, snapshot.History), ct);
    }
}

public sealed class ReleasePaymentAllocation(IPaymentSettlementStore store, TimeProvider clock)
{
    public Task<SettlementWriteResult> ExecuteAsync(ReleaseSettlementRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.Confirmed || request.OrganizationId == Guid.Empty ||
            request.ActorId == Guid.Empty || request.AllocationId == Guid.Empty)
            return Task.FromResult(new SettlementWriteResult(SettlementWriteError.InvalidRequest));
        var now = clock.GetUtcNow();
        if (now == default)
            return Task.FromResult(new SettlementWriteResult(SettlementWriteError.InvalidRequest));
        var command = new SettlementRelease(request.OrganizationId, request.ActorId, request.AllocationId, now);
        return store.ReleaseAsync(command, allocation => allocation.Release(command.ActorId, command.ReleasedAt), ct);
    }
}
