using Taxora.Api.Accounting;

namespace Taxora.Domain.Accounting;

public enum ManualPostingTemplate { Expense = 1, Loan = 2 }

public sealed record ManualPostingInput(ManualPostingTemplate Template, decimal Gross, decimal StatedVat,
    string? PaymentAccount, string? Category = null, bool DeductVat = false, string? LoanAccount = null,
    decimal Principal = 0m, decimal Interest = 0m, decimal Fees = 0m);

public sealed record ManualPostingResult(IReadOnlyList<ExpenseDraftLine> Lines, string? ExpenseAccount,
    decimal DeductibleVat, string? Error);

// Admin-entered treatment that completes a document. Same contract as an approved proposal, not a ledger entry.
public static class ManualPosting
{
    public const string Version = "admin-manual-v1";

    public static ManualPostingResult Build(ManualPostingInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!ExpensePostingPolicy.IsValidMoney(input.Gross) || !ExpensePostingPolicy.IsValidMoney(input.StatedVat) ||
            !ExpensePostingPolicy.HasValidSourceBounds(input.Gross, input.StatedVat))
            return Fail("invalid_amounts");
        if (!ExpensePostingPolicy.IsPreviewPaymentAccount(input.PaymentAccount)) return Fail("invalid_payment_account");
        return input.Template switch
        {
            ManualPostingTemplate.Expense => Expense(input),
            ManualPostingTemplate.Loan => Loan(input),
            _ => Fail("invalid_template")
        };
    }

    private static ManualPostingResult Expense(ManualPostingInput input)
    {
        var account = ExpenseCategoryPolicy.SuggestedAccount(input.Category);
        if (input.Category is null or "vehicle_lease" || account is null) return Fail("invalid_category");
        if (PlacementKnowledge.HasNoVat(input.Category) && (input.DeductVat || input.StatedVat != 0m)) return Fail("unexpected_vat");
        var deductible = input.DeductVat ? input.StatedVat : 0m;
        var lines = ExpensePostingPolicy.BuildLines(input.Gross, input.StatedVat, account, input.PaymentAccount, deductible);
        return lines.Count == 0 ? Fail("unbalanced") : new(lines, account, deductible, null);
    }

    // Amortization is a liability decrease; interest and fees are costs. Loans carry no VAT.
    private static ManualPostingResult Loan(ManualPostingInput input)
    {
        if (input.StatedVat != 0m || input.DeductVat) return Fail("unexpected_vat");
        if (input.LoanAccount is not ("2350" or "2410")) return Fail("invalid_loan_account");
        if (input.Principal <= 0m || input.Interest < 0m || input.Fees < 0m ||
            !ExpensePostingPolicy.IsValidMoney(input.Principal) || !ExpensePostingPolicy.IsValidMoney(input.Interest) ||
            !ExpensePostingPolicy.IsValidMoney(input.Fees))
            return Fail("invalid_split");
        if (input.Principal + input.Interest + input.Fees != input.Gross) return Fail("split_mismatch");
        var lines = new List<ExpenseDraftLine> { new(input.LoanAccount, input.Principal, 0m) };
        if (input.Interest > 0m) lines.Add(new("8410", input.Interest, 0m));
        if (input.Fees > 0m) lines.Add(new("6991", input.Fees, 0m));
        lines.Add(new(input.PaymentAccount!, 0m, input.Gross));
        return ExpensePostingPolicy.IsBalanced(lines) ? new(lines.AsReadOnly(), null, 0m, null) : Fail("unbalanced");
    }

    private static ManualPostingResult Fail(string error) => new(Array.Empty<ExpenseDraftLine>(), null, 0m, error);
}
