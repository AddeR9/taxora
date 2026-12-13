using Taxora.Api.Accounting;
using Taxora.Domain.Payments;

namespace Taxora.Domain.Accounting;

// Initial replacement policy: correct the expense account only. The existing
// gross payment, deducted VAT, payment account and evidence stay unchanged.
// No invented settlement, VAT reassessment or cross-period tax correction.
public static class JournalReplacement
{
    public const string RuleVersion = "cash-expense-reclassification-v1";

    public static IReadOnlyList<PostingLine> BuildLines(JournalEntry original, string expenseAccount)
    {
        ArgumentNullException.ThrowIfNull(original);
        if (original.RuleVersion != CashRecognitionPolicy.RuleVersion ||
            !ExpensePostingPolicy.IsExpenseAccount(expenseAccount) ||
            original.Lines.Count is < 2 or > 3)
            throw new InvalidOperationException("Unsupported original expense or replacement account.");
        var expense = original.Lines[0];
        var payment = original.Lines[^1];
        var vat = original.Lines.Count == 3 ? original.Lines[1] : null;
        if (!ExpensePostingPolicy.IsExpenseAccount(expense.Account) || expense.Account == expenseAccount ||
            expense.Side != PostingSide.Debit || payment.Side != PostingSide.Credit ||
            payment.Account is not ("1930" or "1910" or "2018") ||
            (vat is not null && (vat.Account != "2641" || vat.Side != PostingSide.Debit)))
            throw new InvalidOperationException("Only a changed ordinary expense account is supported.");
        var deductible = vat?.Amount.Value ?? 0m;
        var draft = ExpensePostingPolicy.BuildLines(payment.Amount.Value, deductible,
            expenseAccount, payment.Account, deductible);
        if (draft.Count != original.Lines.Count)
            throw new InvalidOperationException("Invalid replacement arithmetic.");
        return Array.AsReadOnly(draft.Select(l => l.Debit > 0m
            ? new PostingLine(l.Account, PostingSide.Debit, new SekAmount(l.Debit))
            : new PostingLine(l.Account, PostingSide.Credit, new SekAmount(l.Credit))).ToArray());
    }
}
