namespace Taxora.Api.Accounting;

// Conservative assistance only. No positive VAT deduction is inferred from a category.
public sealed record ExpenseGuidance(string State, string? SuggestedAccount, decimal? SuggestedDeductibleVat,
    IReadOnlyList<string> Questions);
public static class ExpenseReviewGuidance
{
    private static readonly HashSet<string> OrdinaryAccounts = new()
        { "5611", "5612", "5613", "5616", "6212", "6530" };

    public static ExpenseGuidance Build(ExpenseValidationResult validation, string? account, decimal? statedVat)
    {
        if (!validation.IsStructurallyValid || account is null || !OrdinaryAccounts.Contains(account))
            return new("special_review", null, null, Array.Empty<string>());
        var questions = new List<string> { "payment" };
        // Explicit zero VAT supports a zero deduction only; it does not resolve reverse charge.
        // Foreign and complex documents are outside this initial workflow.
        if (statedVat != 0m) questions.Add("vat_review");
        return new("needs_information", account, statedVat == 0m ? 0m : null, questions.AsReadOnly());
    }
}
