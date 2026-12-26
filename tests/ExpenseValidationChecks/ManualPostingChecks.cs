using Taxora.Domain.Accounting;

internal static class ManualPostingChecks
{
    internal static void Run()
    {
        static void Check(bool value, string name)
        {
            if (!value) throw new Exception("Manual posting: " + name);
        }
        static string Lines(ManualPostingResult r) => string.Join(";", r.Lines.Select(l => $"{l.Account}:{l.Debit}:{l.Credit}"));

        var congestion = ManualPosting.Build(new(ManualPostingTemplate.Expense, 357m, 0m, "2440", "congestion_tax"));
        Check(congestion.Error is null && Lines(congestion) == "5616:357:0;2440:0:357", "congestion tax without VAT");
        Check(ManualPosting.Build(new(ManualPostingTemplate.Expense, 357m, 20m, "1930", "congestion_tax")).Error == "unexpected_vat",
            "congestion tax never carries VAT");
        var fuel = ManualPosting.Build(new(ManualPostingTemplate.Expense, 125m, 25m, "1930", "fuel", DeductVat: true));
        Check(Lines(fuel) == "5611:100:0;2641:25:0;1930:0:125" && fuel.DeductibleVat == 25m, "fuel with deductible VAT");
        Check(Lines(ManualPosting.Build(new(ManualPostingTemplate.Expense, 125m, 25m, "1930", "fuel"))) == "5611:125:0;1930:0:125",
            "VAT not deducted goes to the cost");
        Check(ManualPosting.Build(new(ManualPostingTemplate.Expense, 100m, 0m, "1930", "vehicle_lease")).Error == "invalid_category", "leasing excluded");
        Check(ManualPosting.Build(new(ManualPostingTemplate.Expense, 100m, 0m, "1930", "unknown")).Error == "invalid_category", "category needs account");
        Check(ManualPosting.Build(new(ManualPostingTemplate.Expense, 100m, 0m, "3010", "fuel")).Error == "invalid_payment_account", "payment account allowlist");
        Check(ManualPosting.Build(new(ManualPostingTemplate.Expense, 100m, 120m, "1930", "fuel")).Error == "invalid_amounts", "VAT above gross");

        var loan = ManualPosting.Build(new(ManualPostingTemplate.Loan, 3500m, 0m, "1930", LoanAccount: "2350",
            Principal: 3000m, Interest: 450m, Fees: 50m));
        Check(loan.Error is null && Lines(loan) == "2350:3000:0;8410:450:0;6991:50:0;1930:0:3500" && loan.ExpenseAccount is null,
            "loan split into amortization, interest and fee");
        Check(ManualPosting.Build(new(ManualPostingTemplate.Loan, 3500m, 0m, "1930", LoanAccount: "2350", Principal: 3000m, Interest: 400m)).Error == "split_mismatch",
            "split must equal gross");
        Check(ManualPosting.Build(new(ManualPostingTemplate.Loan, 3500m, 100m, "1930", LoanAccount: "2350", Principal: 3400m)).Error == "unexpected_vat",
            "loans have no VAT");
        Check(ManualPosting.Build(new(ManualPostingTemplate.Loan, 3500m, 0m, "1930", LoanAccount: "5611", Principal: 3500m)).Error == "invalid_loan_account",
            "loan account allowlist");
        Check(ManualPosting.Build(new(ManualPostingTemplate.Loan, 3500m, 0m, "1930", LoanAccount: "2350", Principal: 0m, Interest: 3500m)).Error == "invalid_split",
            "amortization required");
        Check(ManualPosting.Build(new((ManualPostingTemplate)0, 100m, 0m, "1930", "fuel")).Error == "invalid_template", "template required");
        Console.WriteLine("Manual posting checks passed.");
    }
}
