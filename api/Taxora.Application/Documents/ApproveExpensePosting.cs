using Taxora.Api.Accounting;

namespace Taxora.Application.Documents;

public sealed record ApproveExpenseCommand(Guid Revision, string? ExpenseAccount, string? PaymentAccount,
    decimal? DeductibleVat, bool Confirmed);
public enum ApproveExpenseError { None, InvalidRequest, Forbidden, InvalidAccounts, SourceChanged,
    InvalidAmounts, InvalidClassification, LeaseReviewRequired, Unbalanced, WriteConflict, PeriodLocked }
public sealed record ApprovalDocumentFacts(decimal? Gross, decimal? Vat, bool InvalidClassification,
    bool IsLease, InvoiceLineAssessment? InvoiceLines, bool LeaseConfirmed);
public sealed record ExpenseApproval(string ExpenseAccount, string PaymentAccount, decimal DeductibleVat,
    IReadOnlyList<ExpenseDraftLine> Lines, Guid ApprovedBy, Guid AgencyId, DateTimeOffset ApprovedAt);

public interface IExpenseApprovalStore
{
    Task<Guid?> FindWriterAgencyAsync(Guid userId, Guid organizationId, CancellationToken ct);
    Task<ApprovalDocumentFacts?> ReadAsync(Guid userId, Guid organizationId, Guid agencyId,
        Guid documentId, Guid revision, CancellationToken ct);
    // Recheck the same active membership, document scope and revision on the conditional write.
    // Returns None, WriteConflict, or PeriodLocked when nothing was written.
    Task<ApproveExpenseError> SaveAsync(Guid organizationId, Guid documentId, Guid revision,
        ExpenseApproval approval, CancellationToken ct);
}

public sealed class ApproveExpensePosting(IExpenseApprovalStore store, TimeProvider clock)
{
    public async Task<ApproveExpenseError> ExecuteAsync(Guid userId, Guid organizationId, Guid documentId,
        ApproveExpenseCommand input, CancellationToken ct)
    {
        if (!input.Confirmed) return ApproveExpenseError.InvalidRequest;
        var agency = await store.FindWriterAgencyAsync(userId, organizationId, ct);
        if (agency is null) return ApproveExpenseError.Forbidden;
        if (!ExpensePostingPolicy.IsExpenseAccount(input.ExpenseAccount) ||
            !ExpensePostingPolicy.IsAgencyPaymentAccount(input.PaymentAccount) ||
            input.DeductibleVat is not decimal confirmedVat || !ExpensePostingPolicy.IsValidMoney(confirmedVat))
            return ApproveExpenseError.InvalidAccounts;

        var facts = await store.ReadAsync(userId, organizationId, agency.Value, documentId, input.Revision, ct);
        if (facts is null) return ApproveExpenseError.SourceChanged;
        if (facts.Gross is not decimal gross || facts.Vat is not decimal vat ||
            !ExpensePostingPolicy.HasValidSourceBounds(gross, vat) ||
            !ExpensePostingPolicy.IsValidDeductibleVat(gross, vat, confirmedVat))
            return ApproveExpenseError.InvalidAmounts;
        if (facts.InvalidClassification) return ApproveExpenseError.InvalidClassification;
        if (facts.IsLease && (LeaseRules.Breakdown(facts.InvoiceLines, gross) is null ||
            !facts.LeaseConfirmed || input.ExpenseAccount != "5615"))
            return ApproveExpenseError.LeaseReviewRequired;

        var lines = ExpensePostingPolicy.BuildLines(gross, vat, input.ExpenseAccount, input.PaymentAccount, confirmedVat);
        if (!ExpensePostingPolicy.IsBalanced(lines)) return ApproveExpenseError.Unbalanced;
        var approval = new ExpenseApproval(input.ExpenseAccount!, input.PaymentAccount!, confirmedVat,
            lines, userId, agency.Value, clock.GetUtcNow());
        return await store.SaveAsync(organizationId, documentId, input.Revision, approval, ct);
    }
}
