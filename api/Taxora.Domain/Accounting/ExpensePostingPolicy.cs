namespace Taxora.Api.Accounting;

// Shared arithmetic and account policy for the existing ordinary expense flows.
// Neither a preview nor an approved proposal constitutes a ledger posting.
public static class ExpensePostingPolicy
{
    private static readonly HashSet<string> ExpenseAccounts = new(StringComparer.Ordinal)
        { "5611", "5612", "5613", "5615", "5616", "5619", "6212", "6530" };

    public static bool IsExpenseAccount(string? account) =>
        account is not null && ExpenseAccounts.Contains(account);

    public static bool IsAgencyPaymentAccount(string? account) => account is "1930" or "2440";

    public static bool IsPreviewPaymentAccount(string? account) =>
        IsAgencyPaymentAccount(account) || account is "2018" or "1910";

    public static bool IsValidMoney(decimal value) =>
        value >= 0m && value <= 9999999999999999m && decimal.Round(value, 2) == value;

    // Common bounds. Preview additionally requires structural source validation,
    // a matching net amount and the existing precision/maximum checks.
    public static bool HasValidSourceBounds(decimal gross, decimal statedVat) =>
        gross > 0m && statedVat >= 0m && statedVat <= gross;

    public static bool IsValidDeductibleVat(decimal gross, decimal statedVat, decimal? deductibleVat) =>
        deductibleVat is decimal vat && vat >= 0m && vat <= statedVat && vat < gross && decimal.Round(vat, 2) == vat;

    public static IReadOnlyList<ExpenseDraftLine> BuildLines(decimal gross, decimal statedVat,
        string? expenseAccount, string? paymentAccount, decimal? deductibleVat)
    {
        if (!HasValidSourceBounds(gross, statedVat) || !IsExpenseAccount(expenseAccount) ||
            !IsPreviewPaymentAccount(paymentAccount) || !IsValidDeductibleVat(gross, statedVat, deductibleVat))
            return Array.Empty<ExpenseDraftLine>();

        var deductible = deductibleVat!.Value;
        var lines = new List<ExpenseDraftLine> { new(expenseAccount!, gross - deductible, 0m) };
        if (deductible > 0m) lines.Add(new("2641", deductible, 0m));
        lines.Add(new(paymentAccount!, 0m, gross));
        return IsBalanced(lines) ? lines.AsReadOnly() : Array.Empty<ExpenseDraftLine>();
    }

    public static bool IsBalanced(IReadOnlyList<ExpenseDraftLine> lines) =>
        lines.Count >= 2 && lines.Sum(line => line.Debit) == lines.Sum(line => line.Credit);
}
