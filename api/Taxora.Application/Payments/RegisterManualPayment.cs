using Taxora.Domain.Payments;

namespace Taxora.Application.Payments;

public enum ManualPaymentError { None, InvalidRequest, NotAuthorized, NotFound, SourceChanged, UnsupportedEvidence, AlreadyRegistered, Conflict }
public sealed record RegisterManualPaymentRequest(Guid OrganizationId, Guid ActorId, Guid DocumentId,
    Guid DocumentRevision, Guid PaymentId, Guid AllocationId, DateOnly PaymentDate, decimal Amount, bool Confirmed);
public sealed record ManualPaymentResult(ManualPaymentError Error, Guid? PaymentId = null, Guid? AllocationId = null);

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
        if (!request.Confirmed || request.OrganizationId == Guid.Empty || request.ActorId == Guid.Empty ||
            request.DocumentId == Guid.Empty || request.DocumentRevision == Guid.Empty ||
            request.PaymentId == Guid.Empty || request.AllocationId == Guid.Empty ||
            request.PaymentDate == default || now == default ||
            request.PaymentDate > DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(now, "Europe/Stockholm").DateTime))
            return Task.FromResult(new ManualPaymentResult(ManualPaymentError.InvalidRequest));
        try { _ = new SekAmount(request.Amount); }
        catch (ArgumentOutOfRangeException) { return Task.FromResult(new ManualPaymentResult(ManualPaymentError.InvalidRequest)); }
        return store.RegisterAsync(request, now, ct);
    }
}
