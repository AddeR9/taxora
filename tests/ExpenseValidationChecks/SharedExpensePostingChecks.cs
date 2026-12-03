using Taxora.Api.Accounting;

internal static class SharedExpensePostingChecks
{
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("Failed: " + name);
    }

    public static void Run()
    {
        string[] expenseAccounts = ["5611", "5612", "5613", "5615", "5616", "5619", "6212", "6530"];
        string[] agencyAccounts = ["1930", "2440"];
        string[] previewAccounts = ["1930", "2440", "2018", "1910"];
        Check(expenseAccounts.All(ExpensePostingPolicy.IsExpenseAccount) &&
            !ExpensePostingPolicy.IsExpenseAccount("9999") && !ExpensePostingPolicy.IsExpenseAccount(null),
            "unchanged expense account allowlist");
        Check(agencyAccounts.All(ExpensePostingPolicy.IsAgencyPaymentAccount) &&
            previewAccounts.All(ExpensePostingPolicy.IsPreviewPaymentAccount) &&
            !ExpensePostingPolicy.IsAgencyPaymentAccount("2018") && !ExpensePostingPolicy.IsAgencyPaymentAccount("1910") &&
            !ExpensePostingPolicy.IsPreviewPaymentAccount("9999") && !ExpensePostingPolicy.IsAgencyPaymentAccount(null),
            "preview and agency approval retain different payment account scopes");

        var validation = new ExpenseValidationResult(1000m, Array.Empty<string>());
        foreach (var expense in expenseAccounts)
        foreach (var payment in previewAccounts)
        foreach (var vat in new[] { 0m, 125m, 250m })
        {
            var shared = ExpensePostingPolicy.BuildLines(1250m, 250m, expense, payment, vat);
            var preview = ExpensePostingPreview.Build(validation, 1250m, 250m, expense, payment, vat, true, true);
            Check(preview.HasBalancedPreview && preview.Lines.SequenceEqual(shared), "shared preview arithmetic");
            Check(shared[0] == new ExpenseDraftLine(expense, 1250m - vat, 0m) &&
                shared[^1] == new ExpenseDraftLine(payment, 0m, 1250m) &&
                shared.Count == (vat > 0m ? 3 : 2), "expense, VAT, payment and line order");
            if (vat > 0m) Check(shared[1] == new ExpenseDraftLine("2641", vat, 0m), "VAT debit");
        }

        Check(ExpensePostingPolicy.BuildLines(1000m, 0m, "5612", "1930", 0m).Count == 2,
            "zero VAT source yields no VAT line");
        foreach (var invalid in new decimal?[] { null, -1m, 251m, 125.001m, decimal.MaxValue })
            Check(ExpensePostingPolicy.BuildLines(1250m, 250m, "5611", "1930", invalid).Count == 0,
                "invalid deduction rejected");
        Check(ExpensePostingPolicy.BuildLines(100m, 100m, "5611", "1930", 100m).Count == 0 &&
            ExpensePostingPolicy.BuildLines(0m, 0m, "5611", "1930", 0m).Count == 0 &&
            ExpensePostingPolicy.BuildLines(100m, 101m, "5611", "1930", 0m).Count == 0 &&
            ExpensePostingPolicy.BuildLines(100m, -1m, "5611", "1930", 0m).Count == 0 &&
            ExpensePostingPolicy.BuildLines(100m, 0m, "9999", "1930", 0m).Count == 0 &&
            ExpensePostingPolicy.BuildLines(100m, 0m, "5611", "9999", 0m).Count == 0, "source and account guards");
        Check(ExpensePostingPreview.Build(validation, 1250m, 250m, "5611", "1930", 250m, false, true).Lines.Count == 0 &&
            ExpensePostingPreview.Build(validation, 1250m, 250m, "5611", "1930", 250m, true, false).Lines.Count == 0 &&
            ExpensePostingPreview.Build(validation with { NetAmount = 999m }, 1250m, 250m, "5611", "1930", 250m, true, true).Lines.Count == 0,
            "preview confirmation and source validation preserved");
        Check(!ExpensePostingPolicy.IsBalanced([new("5611", 1m, 0m), new("1930", 0m, 2m)]), "unbalanced proposal rejected");
        Console.WriteLine("Shared expense posting policy checks passed.");
    }
}
