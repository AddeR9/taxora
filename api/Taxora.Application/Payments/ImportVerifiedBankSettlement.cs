namespace Taxora.Application.Payments;

public enum BankSettlementImportError
{
    None, InvalidRequest, NotAuthorized, NotFound, SourceChanged,
    UnsupportedEvidence, AlreadyImported, Conflict
}

public sealed record ImportVerifiedBankSettlementRequest(Guid OrganizationId, Guid ActorId,
    Guid LinkId, Guid TransactionId, Guid DocumentId, Guid DocumentRevision, int ReviewVersion,
    DateOnly VerifiedPaymentDate, Guid PaymentId, Guid AllocationId, Guid EventId,
    bool Confirmed);

public sealed record BankSettlementImportResult(BankSettlementImportError Error, Guid? EventId = null);

// Narrow first adapter for an explicitly verified full outgoing invoice settlement.
// The payment date is supplied by the verifier, never inferred from bank booking date.
public interface IVerifiedBankSettlementStore
{
    Task<BankSettlementImportResult> ImportAsync(ImportVerifiedBankSettlementRequest request,
        DateTimeOffset now, CancellationToken ct);
}

public sealed class ImportVerifiedBankSettlement(IVerifiedBankSettlementStore store, TimeProvider clock)
{
    public Task<BankSettlementImportResult> ExecuteAsync(ImportVerifiedBankSettlementRequest request,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.GetUtcNow();
        if (!request.Confirmed || request.OrganizationId == Guid.Empty || request.ActorId == Guid.Empty ||
            request.LinkId == Guid.Empty || request.TransactionId == Guid.Empty || request.DocumentId == Guid.Empty ||
            request.DocumentRevision == Guid.Empty || request.ReviewVersion <= 0 ||
            !PaymentEvidenceDate.IsValid(request.VerifiedPaymentDate, now) || request.PaymentId == Guid.Empty ||
            request.AllocationId == Guid.Empty || request.EventId == Guid.Empty)
            return Task.FromResult(new BankSettlementImportResult(BankSettlementImportError.InvalidRequest));
        return store.ImportAsync(request, now, ct);
    }
}
