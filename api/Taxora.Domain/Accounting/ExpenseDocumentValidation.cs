namespace Taxora.Api.Accounting;

// Structural checks only. Passing does not establish deductibility, authenticity,
// payment account ownership, or readiness to post.
public sealed record ExpenseValidationResult(decimal? NetAmount, IReadOnlyList<string> Issues)
{
    public bool IsStructurallyValid => Issues.Count == 0;
}

public static class ExpenseDocumentValidation
{
    private const decimal MaximumAmount = 9999999999999999m;
    public const string RuleVersion = "expense-validation-v1";

    public static ExpenseValidationResult Validate(string? kind, DateOnly? date,
        string? supplier, string? currency, decimal? gross, decimal? vat,
        bool ambiguous, bool isTestDocument, DateOnly today)
    {
        var issues = new List<string>();
        if (kind is not ("receipt" or "invoice")) issues.Add("unsupported_document_kind");
        if (ambiguous) issues.Add("ambiguous_document");
        if (isTestDocument) issues.Add("test_document");
        if (date is null || date > today) issues.Add("missing_or_future_date");
        if (string.IsNullOrWhiteSpace(supplier) || supplier.Length > 250 ||
            supplier.Any(char.IsControl)) issues.Add("invalid_supplier");
        if (currency != "SEK") issues.Add("unsupported_or_missing_currency");

        static bool ValidMoney(decimal value) =>
            value >= 0m && value <= MaximumAmount && decimal.Round(value, 2) == value;

        var grossValid = gross is decimal g && g > 0m && ValidMoney(g);
        var vatValid = vat is decimal v && ValidMoney(v);
        if (!grossValid) issues.Add("invalid_gross_amount");
        if (!vatValid) issues.Add("invalid_or_missing_vat");
        if (grossValid && vatValid && vat!.Value > gross!.Value)
            issues.Add("vat_exceeds_gross");

        // A net amount is a mathematical result, not a deductible expense.
        decimal? net = grossValid && vatValid && vat!.Value <= gross!.Value
            ? gross.Value - vat.Value : null;
        return new ExpenseValidationResult(net, issues.AsReadOnly());
    }
}
