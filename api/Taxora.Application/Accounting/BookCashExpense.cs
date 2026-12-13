namespace Taxora.Application.Accounting;

// Internal command: the payment has already been confirmed. A new definitive
// confirmation is explicit and bound to the exact document, payment and period.
// No payment is created here, and a payment confirmation alone is not booking.
public sealed record BookCashExpenseRequest(RegisterJournalEntryRequest Registration,
    Guid DocumentId, Guid AllocationId, Guid PaymentId, Guid FiscalYearId,
    DateOnly ExpectedPaymentDate, decimal ExpectedGross, string ExpectedExpenseAccount);

public interface ICashExpenseBookingStore
{
    Task<JournalRegistrationResult> BookAsync(BookCashExpenseRequest request,
        DateTimeOffset now, CancellationToken ct);
}

public sealed class BookCashExpense(ICashExpenseBookingStore store, TimeProvider clock)
{
    public Task<JournalRegistrationResult> ExecuteAsync(BookCashExpenseRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.GetUtcNow();
        if (request.Registration is null || !RegisterJournalEntry.IsValid(request.Registration, now) ||
            request.DocumentId == Guid.Empty || request.AllocationId == Guid.Empty ||
            request.PaymentId == Guid.Empty || request.FiscalYearId == Guid.Empty ||
            request.ExpectedPaymentDate == default || request.ExpectedGross <= 0m ||
            !Taxora.Api.Accounting.ExpensePostingPolicy.IsValidMoney(request.ExpectedGross) ||
            request.Registration.DeductibleVat >= request.ExpectedGross ||
            !Taxora.Api.Accounting.ExpensePostingPolicy.IsExpenseAccount(request.ExpectedExpenseAccount))
            return Task.FromResult(new JournalRegistrationResult(JournalRegistrationError.InvalidRequest));
        return store.BookAsync(request, now, ct);
    }
}
