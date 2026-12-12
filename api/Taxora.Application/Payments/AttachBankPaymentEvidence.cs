namespace Taxora.Application.Payments;

public enum AttachBankEvidenceError { None, InvalidRequest, NotAuthorized, NotFound, SourceChanged, Conflict }
public sealed record AttachBankEvidenceRequest(Guid OrganizationId, Guid ActorId, Guid TransactionId,
    int ReviewVersion, Guid DocumentId, Guid DocumentRevision, Guid PaymentId, Guid LinkId, bool Confirmed, DateOnly? ConfirmedPaymentDate = null, bool ExplicitSelection = false);

public interface IBankPaymentEvidenceStore
{
    Task<AttachBankEvidenceError> AttachAsync(AttachBankEvidenceRequest request, DateTimeOffset now, CancellationToken ct);
}

// Supplements an existing payment identity; never creates a payment, allocation or event.
public sealed class AttachBankPaymentEvidence(IBankPaymentEvidenceStore store, TimeProvider clock)
{
    public Task<AttachBankEvidenceError> ExecuteAsync(AttachBankEvidenceRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.GetUtcNow();
        if (!request.Confirmed || request.OrganizationId == Guid.Empty || request.ActorId == Guid.Empty ||
            request.TransactionId == Guid.Empty || request.DocumentId == Guid.Empty ||
            request.DocumentRevision == Guid.Empty || request.PaymentId == Guid.Empty ||
            request.LinkId == Guid.Empty || request.ReviewVersion <= 0 || now == default ||
            (request.ExplicitSelection && request.ConfirmedPaymentDate is null) ||
            (request.ConfirmedPaymentDate is DateOnly date && !PaymentEvidenceDate.IsValid(date,now)))
            return Task.FromResult(AttachBankEvidenceError.InvalidRequest);
        return store.AttachAsync(request, now, ct);
    }
}
