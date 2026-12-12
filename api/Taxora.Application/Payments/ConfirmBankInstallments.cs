using Taxora.Api.Accounting;

namespace Taxora.Application.Payments;

public sealed record BankInstallmentItem(Guid TransactionId,int ReviewVersion,DateOnly PaymentDate);
public sealed record BankInstallmentRequest(Guid OrganizationId,Guid ActorId,Guid DocumentId,Guid DocumentRevision,
    IReadOnlyList<BankInstallmentItem> Items,bool Confirmed,bool ExplicitSelection=false);
public sealed record BankInstallmentRow(Guid TransactionId,int ReviewVersion,DateOnly BookingDate,decimal Amount);
public sealed record BankInstallmentGroup(Guid DocumentId,Guid DocumentRevision,string Supplier,DateOnly DocumentDate,DateOnly LatestPaymentDate,IReadOnlyList<BankInstallmentRow> Rows,decimal? InvoiceAmount=null);
public sealed record BankInstallmentSuggestions(bool Available,IReadOnlyList<BankInstallmentGroup> Groups);

public interface IBankInstallmentStore
{
    Task<ManualPaymentError> ConfirmAsync(BankInstallmentRequest request,DateTimeOffset now,CancellationToken ct);
}

public sealed class ConfirmBankInstallments(IBankInstallmentStore store,TimeProvider clock)
{
    public Task<ManualPaymentError> ExecuteAsync(BankInstallmentRequest request,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now=clock.GetUtcNow();
        if(!request.Confirmed || request.OrganizationId==Guid.Empty || request.ActorId==Guid.Empty ||
            request.DocumentId==Guid.Empty || request.DocumentRevision==Guid.Empty || request.Items is null ||
            request.Items.Count is <2 or >BankInstallmentMatching.MaximumGroupSize ||
            request.Items.Any(i=>i is null || i.TransactionId==Guid.Empty || i.ReviewVersion<=0 ||
                !PaymentEvidenceDate.IsValid(i.PaymentDate,now)) ||
            request.Items.Select(i=>i.TransactionId).Distinct().Count()!=request.Items.Count)
            return Task.FromResult(ManualPaymentError.InvalidRequest);
        return store.ConfirmAsync(request with {Items=request.Items.ToArray()},now,ct);
    }
}
