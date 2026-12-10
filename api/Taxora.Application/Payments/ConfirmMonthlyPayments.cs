namespace Taxora.Application.Payments;

// Explicitly selected new full payments, not a declaration that all documents
// are complete. No month lock or ledger posting. Entire batch succeeds or rolls back.
public sealed record MonthlyPaymentItem(Guid DocumentId, Guid DocumentRevision, Guid PaymentId,
    Guid AllocationId, DateOnly PaymentDate, decimal Amount);
public sealed record ConfirmMonthlyPaymentsRequest(Guid OrganizationId, Guid ActorId,
    DateOnly Month, IReadOnlyList<MonthlyPaymentItem> Items, bool Confirmed, bool RequireCurrentProposal = false);
public sealed record MonthlyPaymentResult(ManualPaymentError Error, int Count = 0, Guid? FailedDocumentId = null);

public interface IMonthlyPaymentStore
{
    Task<MonthlyPaymentResult> ConfirmAsync(IReadOnlyList<RegisterManualPaymentRequest> requests,
        DateTimeOffset now, CancellationToken ct);
}

public sealed class ConfirmMonthlyPayments(IMonthlyPaymentStore store, TimeProvider clock)
{
    public Task<MonthlyPaymentResult> ExecuteAsync(ConfirmMonthlyPaymentsRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.GetUtcNow();
        if (!request.Confirmed || request.Month == default || request.Month.Day != 1 ||
            request.Items is null || request.Items.Count is < 1 or > 200 ||
            request.Items.Any(i => i is null))
            return Invalid();
        var items = request.Items.ToArray();
        if (items.Select(i => i.DocumentId).Distinct().Count() != items.Length ||
            items.Select(i => i.PaymentId).Distinct().Count() != items.Length ||
            items.Select(i => i.AllocationId).Distinct().Count() != items.Length ||
            items.Any(i => i.PaymentDate.Year != request.Month.Year || i.PaymentDate.Month != request.Month.Month))
            return Invalid();
        var commands = items.Select(i => new RegisterManualPaymentRequest(request.OrganizationId, request.ActorId,
            i.DocumentId, i.DocumentRevision, i.PaymentId, i.AllocationId, i.PaymentDate, i.Amount, true, RequireCurrentProposal: request.RequireCurrentProposal)).ToArray();
        return commands.All(i => RegisterManualPayment.IsValid(i, now))
            ? store.ConfirmAsync(commands, now, ct) : Invalid();
    }

    private static Task<MonthlyPaymentResult> Invalid() =>
        Task.FromResult(new MonthlyPaymentResult(ManualPaymentError.InvalidRequest));
}
