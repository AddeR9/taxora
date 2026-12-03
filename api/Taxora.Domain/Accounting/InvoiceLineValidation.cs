using System.Text.Json.Serialization;

namespace Taxora.Api.Accounting;

public sealed record InvoiceLineReading(
    [property: JsonPropertyName("description")] string? Description,
    [property: JsonPropertyName("amount")] decimal? Amount,
    [property: JsonPropertyName("nature")] string? Nature,
    [property: JsonPropertyName("subscription_suffix")] string? SubscriptionSuffix = null);

public sealed record InvoiceLineAssessment(
    IReadOnlyList<InvoiceLineReading> Lines, decimal? Sum, IReadOnlyList<string> Issues)
{
    public bool Reconciled => Issues.Count == 0;
}

// Reconciliation alone never establishes business use, VAT treatment or posting eligibility.
public static class InvoiceLineValidation
{
    private const decimal MaximumAmount = 9999999999999999m;
    public static InvoiceLineAssessment? Assess(InvoiceLineReading[]? lines, decimal? gross)
    {
        if (lines is null || lines.Length == 0) return null;
        if (lines.Length > 200)
            return new(Array.Empty<InvoiceLineReading>(), null, new[] { "too_many_lines" });
        var issues = new HashSet<string>();
        var safe = new List<InvoiceLineReading>();
        decimal sum = 0;
        bool allAmounts = true;
        static bool ValidMoney(decimal x) => x >= -MaximumAmount && x <= MaximumAmount && decimal.Round(x, 2) == x;
        foreach (var line in lines)
        {
            if (line is null) { issues.Add("invalid_line"); allAmounts = false; continue; }
            var description = line.Description?.Trim();
            if (string.IsNullOrWhiteSpace(description) || description.Length > 180 || description.Any(char.IsControl))
            { issues.Add("invalid_description"); description = null; }
            var nature = line.Nature;
            if (nature is not ("expense" or "loan_principal" or "interest" or "fee" or "asset_installment" or "rounding" or "unknown" or "lease_periodic" or "lease_initial" or "lease_deposit" or "lease_buyout" or "lease_other"))
            { issues.Add("invalid_nature"); nature = "unknown"; }
            if (nature == "unknown") issues.Add("unknown_nature");
            var amount = line.Amount;
            if (amount is not decimal value || !ValidMoney(value))
            { issues.Add("invalid_line_amount"); allAmounts = false; amount = null; }
            else sum += value;
            var suffix = line.SubscriptionSuffix is { Length: 4 } digits && digits.All(c => c is >= '0' and <= '9') ? digits : null;
            safe.Add(new(description, amount, nature, suffix));
        }
        if (gross is not decimal total || !ValidMoney(total)) issues.Add("invalid_total");
        else if (allAmounts && sum != total) issues.Add("line_total_mismatch");
        return new(safe.AsReadOnly(), allAmounts ? sum : null, issues.OrderBy(x => x).ToArray());
    }
}
