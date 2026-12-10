namespace Taxora.Application.Accounting;

// Owner-confirmed proposal only, not a ledger write. Date and lines are derived
// from persisted evidence, not supplied by the UI.
public sealed record SaveCashExpenseProposalRequest(Guid OrganizationId, Guid ActorId, Guid EventId,
    Guid DocumentRevision, Guid PostingId, Guid FiscalYearId, int Month, Guid ExpectedPeriodRevision,
    string PaymentAccount, decimal DeductibleVat, bool ConfirmedCashMethod,
    bool ConfirmedOrdinaryDomesticExpense, bool ConfirmedNoPriorRecognition, bool Confirmed);
public interface ICashExpenseProposalStore
{
    Task<AccountingWorkspaceResult> SaveCashExpenseAsync(SaveCashExpenseProposalRequest request,
        DateTimeOffset now, CancellationToken ct);
}
public sealed class SaveCashExpenseProposal(ICashExpenseProposalStore store, TimeProvider clock)
{
    public Task<AccountingWorkspaceResult> ExecuteAsync(SaveCashExpenseProposalRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.GetUtcNow();
        if (!request.Confirmed || !request.ConfirmedCashMethod || !request.ConfirmedOrdinaryDomesticExpense ||
            !request.ConfirmedNoPriorRecognition || request.OrganizationId == Guid.Empty || request.ActorId == Guid.Empty ||
            request.EventId == Guid.Empty || request.DocumentRevision == Guid.Empty || request.PostingId == Guid.Empty ||
            request.FiscalYearId == Guid.Empty || request.ExpectedPeriodRevision == Guid.Empty ||
            request.Month is < 1 or > 12 || request.PaymentAccount is not ("1930" or "1910" or "2018") ||
            request.DeductibleVat < 0m || decimal.Round(request.DeductibleVat,2) != request.DeductibleVat || now == default)
            return Task.FromResult(new AccountingWorkspaceResult(AccountingWorkspaceError.InvalidRequest));
        return store.SaveCashExpenseAsync(request, now, ct);
    }
}
