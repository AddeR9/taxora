namespace Taxora.Api.Accounting;

public sealed record ExpenseDraftLine(string Account, decimal Debit, decimal Credit);
public sealed record ExpenseDraftResult(IReadOnlyList<ExpenseDraftLine> Lines, IReadOnlyList<string> Issues)
{
    public bool HasBalancedPreview => Issues.Count == 0 && ExpensePostingPolicy.IsBalanced(Lines);
}

// Preview only: user-confirmed inputs are required. No ledger writes or approval.
public static class ExpensePostingPreview
{
    public const string RuleVersion = "expense-preview-v1";

    public static ExpenseDraftResult Build(ExpenseValidationResult validation,
        decimal gross, decimal statedVat, string? expenseAccount, string? paymentAccount,
        decimal? deductibleVat, bool paymentConfirmed, bool vatConfirmed)
    {
        var issues = new List<string>(validation.Issues);
        if (!validation.IsStructurallyValid)
            issues.Add("invalid_source");
        if (!ExpensePostingPolicy.HasValidSourceBounds(gross, statedVat) ||
            !ExpensePostingPolicy.IsValidMoney(gross) || !ExpensePostingPolicy.IsValidMoney(statedVat))
            issues.Add("invalid_amounts");
        else if (validation.NetAmount != gross - statedVat) issues.Add("invalid_source");
        if (!ExpensePostingPolicy.IsExpenseAccount(expenseAccount))
            issues.Add("expense_account_required");
        if (!paymentConfirmed || !ExpensePostingPolicy.IsPreviewPaymentAccount(paymentAccount))
            issues.Add("payment_account_confirmation_required");
        if (!vatConfirmed || !ExpensePostingPolicy.IsValidDeductibleVat(gross, statedVat, deductibleVat))
            issues.Add("deductible_vat_confirmation_required");
        if (issues.Count != 0) return new ExpenseDraftResult(Array.Empty<ExpenseDraftLine>(), issues.AsReadOnly());
        var lines = ExpensePostingPolicy.BuildLines(gross, statedVat, expenseAccount, paymentAccount, deductibleVat);
        return new ExpenseDraftResult(lines, Array.Empty<string>());
    }
}
