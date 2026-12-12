using Taxora.Domain.Payments;

namespace Taxora.Application.Payments;

public enum ManualPaymentError { None, InvalidRequest, NotAuthorized, NotFound, SourceChanged, UnsupportedEvidence, AlreadyRegistered, Conflict, EventRegistered }
public sealed record RegisterManualPaymentRequest(Guid OrganizationId, Guid ActorId, Guid DocumentId,
    Guid DocumentRevision, Guid PaymentId, Guid AllocationId, DateOnly PaymentDate, decimal Amount, bool Confirmed, Guid? ReplaceAllocationId = null, bool RequireCurrentProposal = false, Guid? ExpectedBankLinkId = null);
public sealed record ManualPaymentResult(ManualPaymentError Error, Guid? PaymentId = null, Guid? AllocationId = null);

public sealed record UndoManualPaymentRequest(Guid OrganizationId, Guid ActorId, Guid DocumentId,
    Guid DocumentRevision, Guid AllocationId, bool Confirmed);

public interface IManualPaymentUndoStore
{
    Task<ManualPaymentResult> UndoAsync(UndoManualPaymentRequest request, DateTimeOffset now, CancellationToken ct);
}

public sealed class UndoManualPayment(IManualPaymentUndoStore store, TimeProvider clock)
{
    public Task<ManualPaymentResult> ExecuteAsync(UndoManualPaymentRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.GetUtcNow();
        if (!request.Confirmed || request.OrganizationId == Guid.Empty || request.ActorId == Guid.Empty ||
            request.DocumentId == Guid.Empty || request.DocumentRevision == Guid.Empty ||
            request.AllocationId == Guid.Empty || now == default)
            return Task.FromResult(new ManualPaymentResult(ManualPaymentError.InvalidRequest));
        return store.UndoAsync(request, now, ct);
    }
}

public interface IManualPaymentStore
{
    Task<ManualPaymentResult> RegisterAsync(RegisterManualPaymentRequest request, DateTimeOffset now, CancellationToken ct);
}

// Owner testimony is explicit evidence, not bank verification. No ledger event is registered here.
public sealed class RegisterManualPayment(IManualPaymentStore store, TimeProvider clock)
{
    public Task<ManualPaymentResult> ExecuteAsync(RegisterManualPaymentRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.GetUtcNow();
        return IsValid(request, now)
            ? store.RegisterAsync(request, now, ct)
            : Task.FromResult(new ManualPaymentResult(ManualPaymentError.InvalidRequest));
    }

    internal static bool IsValid(RegisterManualPaymentRequest request, DateTimeOffset now)
    {
        if (!request.Confirmed || request.OrganizationId == Guid.Empty || request.ActorId == Guid.Empty ||
            request.DocumentId == Guid.Empty || request.DocumentRevision == Guid.Empty ||
            request.PaymentId == Guid.Empty || request.AllocationId == Guid.Empty ||
            request.ReplaceAllocationId == Guid.Empty || request.ReplaceAllocationId == request.AllocationId ||
            (request.RequireCurrentProposal && (request.ReplaceAllocationId.HasValue || request.ExpectedBankLinkId.HasValue)) ||
            request.ExpectedBankLinkId == Guid.Empty || (request.ExpectedBankLinkId.HasValue && request.ReplaceAllocationId.HasValue) ||
            !PaymentEvidenceDate.IsValid(request.PaymentDate, now))
            return false;
        try { _ = new SekAmount(request.Amount); }
        catch (ArgumentOutOfRangeException) { return false; }
        return true;
    }
}
