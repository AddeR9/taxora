using Taxora.Domain.Payments;

namespace Taxora.Application.Payments;

// Records the intended correction, not a financial reversal. The journal
// must subsequently create and link the actual correcting entries.
public sealed record LockedPaymentCorrectionRequest(Guid OrganizationId, Guid ActorId, Guid DocumentId,
    Guid DocumentRevision, Guid AllocationId, Guid EventId, Guid RequestId,
    DateOnly? ReplacementPaymentDate, decimal? ReplacementAmount, bool Confirmed);

public enum LockedPaymentCorrectionError { None, InvalidRequest, NotAuthorized, NotFound, SourceChanged, AlreadyRequested, Conflict }

public interface ILockedPaymentCorrectionStore
{
    Task<LockedPaymentCorrectionError> RequestAsync(LockedPaymentCorrectionRequest request, DateTimeOffset now, CancellationToken ct);
}

public sealed class RequestLockedPaymentCorrection(ILockedPaymentCorrectionStore store, TimeProvider clock)
{
    public Task<LockedPaymentCorrectionError> ExecuteAsync(LockedPaymentCorrectionRequest request,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now=clock.GetUtcNow();
        if(!request.Confirmed || request.OrganizationId==Guid.Empty || request.ActorId==Guid.Empty ||
            request.DocumentId==Guid.Empty || request.DocumentRevision==Guid.Empty || request.AllocationId==Guid.Empty ||
            request.EventId==Guid.Empty || request.RequestId==Guid.Empty || now==default ||
            request.ReplacementPaymentDate.HasValue!=request.ReplacementAmount.HasValue)
            return Task.FromResult(LockedPaymentCorrectionError.InvalidRequest);
        if(request.ReplacementPaymentDate is DateOnly date && !PaymentEvidenceDate.IsValid(date,now))
            return Task.FromResult(LockedPaymentCorrectionError.InvalidRequest);
        if(request.ReplacementAmount is decimal amount)
        {
            try { _=new SekAmount(amount); }
            catch(ArgumentOutOfRangeException) { return Task.FromResult(LockedPaymentCorrectionError.InvalidRequest); }
        }
        return store.RequestAsync(request,now,ct);
    }
}


public sealed record WithdrawLockedPaymentCorrectionRequest(Guid OrganizationId,Guid ActorId,Guid DocumentId,
    Guid DocumentRevision,Guid EventId,Guid RequestId,bool Confirmed);

public interface IWithdrawLockedPaymentCorrectionStore
{
    Task<LockedPaymentCorrectionError> WithdrawAsync(WithdrawLockedPaymentCorrectionRequest request,DateTimeOffset now,CancellationToken ct);
}

public sealed class WithdrawLockedPaymentCorrection(IWithdrawLockedPaymentCorrectionStore store,TimeProvider clock)
{
    public Task<LockedPaymentCorrectionError> ExecuteAsync(WithdrawLockedPaymentCorrectionRequest request,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now=clock.GetUtcNow();
        if(!request.Confirmed || request.OrganizationId==Guid.Empty || request.ActorId==Guid.Empty ||
            request.DocumentId==Guid.Empty || request.DocumentRevision==Guid.Empty || request.EventId==Guid.Empty ||
            request.RequestId==Guid.Empty || now==default)
            return Task.FromResult(LockedPaymentCorrectionError.InvalidRequest);
        return store.WithdrawAsync(request,now,ct);
    }
}
