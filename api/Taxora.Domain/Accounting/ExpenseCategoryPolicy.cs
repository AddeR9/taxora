namespace Taxora.Api.Accounting;

// Shared document taxonomy. This maps preliminary account hints only, never
// permission to post, tax treatment or a confirmed business expense.
public static class ExpenseCategoryPolicy
{
    public static string? SuggestedAccount(string? category) => category switch
    {
        "fuel" => "5611", "vehicle_insurance" => "5612", "vehicle_repair" => "5613",
        "vehicle_tax_or_fee" => "5612", "vehicle_lease" => "5615", "congestion_tax" => "5616", "mobile_phone" => "6212",
        "accounting_service" => "6530", _ => null
    };

    // Preserve the existing manual correction contract; complex documents
    // require their own review workflow, and vehicle wash has no account hint yet.
    public static bool IsManualCorrectionCategory(string? category) =>
        SuggestedAccount(category) is not null || category is "vehicle_wash" or "unknown";
}
