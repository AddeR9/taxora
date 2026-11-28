namespace Taxora.Api.Accounting;

public sealed record ExpenseDraftLine(string Account, decimal Debit, decimal Credit);
public sealed record ExpenseDraftResult(IReadOnlyList<ExpenseDraftLine> Lines, IReadOnlyList<string> Issues)
{
    public bool HasBalancedPreview => Issues.Count == 0 && Lines.Count >= 2 &&
        Lines.Sum(l => l.Debit) == Lines.Sum(l => l.Credit);
}

// Preview only: user-confirmed inputs are required. No ledger writes or approval.
public static class ExpensePostingPreview
{
    private static readonly HashSet<string> ExpenseAccounts = new()
        { "5611", "5612", "5613", "5615", "5616", "5619", "6212", "6530" };
    public const string RuleVersion = "expense-preview-v1";

    public static ExpenseDraftResult Build(ExpenseValidationResult validation,
        decimal gross, decimal statedVat, string? expenseAccount, string? paymentAccount,
        decimal? deductibleVat, bool paymentConfirmed, bool vatConfirmed)
    {
        var issues = new List<string>(validation.Issues);
        if (!validation.IsStructurallyValid || validation.NetAmount != gross - statedVat)
            issues.Add("invalid_source");
        if (gross <= 0 || gross > 9999999999999999m || decimal.Round(gross, 2) != gross ||
            statedVat < 0 || statedVat > gross || decimal.Round(statedVat, 2) != statedVat)
            issues.Add("invalid_amounts");\n        else if (validation.NetAmount != gross - statedVat) issues.Add("invalid_source");
        if (expenseAccount is null || !ExpenseAccounts.Contains(expenseAccount))
            issues.Add("expense_account_required");
        if (!paymentConfirmed || paymentAccount is not ("1930" or "2440" or "2018" or "1910"))
            issues.Add("payment_account_confirmation_required");
        if (!vatConfirmed || deductibleVat is not decimal v || v < 0 || v > statedVat ||
            v >= gross || decimal.Round(v, 2) != v)
            issues.Add("deductible_vat_confirmation_required");
        if (issues.Count != 0) return new ExpenseDraftResult(Array.Empty<ExpenseDraftLine>(), issues.AsReadOnly());
        var deductible = deductibleVat!.Value;
        var lines = new List<ExpenseDraftLine> { new(expenseAccount!, gross - deductible, 0) };
        if (deductible > 0) lines.Add(new("2641", deductible, 0));
        lines.Add(new(paymentAccount!, 0, gross));
        return new ExpenseDraftResult(lines.AsReadOnly(), Array.Empty<string>());
    }
}
