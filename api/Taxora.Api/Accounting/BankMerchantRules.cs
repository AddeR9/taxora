namespace Taxora.Api.Accounting;

// Triage only. Neither business use, deductibility, VAT nor ledger posting is established by a merchant name.
public sealed record BankMerchantSuggestion(string Queue, string? Category);
public static class BankMerchantRules
{
    private static readonly (string Alias, string Category)[] Business =
    {
        ("CIRCLE K", "fuel_or_vehicle_purchase"), ("OKQ8", "fuel_or_vehicle_purchase"),
        ("PREEM", "fuel_or_vehicle_purchase"), ("ST1", "fuel_or_vehicle_purchase"),
        ("CIRCKEL K", "fuel_or_vehicle_purchase"), ("CIRCLEK", "fuel_or_vehicle_purchase"), ("OK Q8", "fuel_or_vehicle_purchase"),
        ("INGO", "fuel_or_vehicle_purchase"), ("TANKA", "fuel_or_vehicle_purchase"), ("GULF", "fuel_or_vehicle_purchase"), ("DIN X", "fuel_or_vehicle_purchase"), ("DINX", "fuel_or_vehicle_purchase"), ("SHELL", "fuel_or_vehicle_purchase"),
        ("GLIMRA", "car_wash"), ("WASH WORLD", "car_wash"), ("DACKIA", "tyres"), ("VIANOR", "tyres"), ("EUROMASTER", "tyres"),
        ("MEKONOMEN", "service_or_parts"), ("EASYPARK", "parking"), ("AIMO PARK", "parking"),
        ("BILPROVNINGEN", "inspection"), ("BESIKTA", "inspection"), ("OPUS BILPROVNING", "inspection"),
        ("TRANSPORTSTYRELSEN", "vehicle_tax_or_fee"), ("TOYOTA FINANS", "financing"),
        ("COMVIQ", "telephony"), ("TELIA", "telephony"), ("TELENOR", "telephony"), ("TELE2", "telephony"), ("AKARNET", "reporting_centre"),
        ("IF FORSAKRING", "insurance"), ("FOLKSAM", "insurance"), ("TRYGG HANSA", "insurance"), ("LANSFORSAKRINGAR", "insurance"),
        ("VATTENFALL INCHARGE", "charging"), ("MER SWEDEN", "charging"), ("IONITY", "charging")
    };
    // Suppressed only in the cost suggestion view. No accounting decision is made.
    // Avoid short ambiguous aliases such as MAX, IF, H&M or TRE in free text.
    private static readonly string[] Private = {
        "ICA", "WILLYS", "LIDL", "COOP", "HEMKOP", "CITY GROSS", "NETTO",
        "MAX HAMBURGARE", "MAX BURGERS", "MCDONALDS", "MC DONALDS", "MCDONALD S", "BURGER KING",
        "BASTARD BURGERS", "SUBWAY", "PIZZA HUT", "ESPRESSO HOUSE", "STARBUCKS",
        "FOODORA", "WOLT", "UBER EATS", "NETFLIX", "SPOTIFY", "DISNEY PLUS",
        "SYSTEMBOLAGET", "BIORIO", "FILMSTADEN", "KAPPAHL", "LINDEX", "ZALANDO", "GINA TRICOT"
    };
    private static readonly string[] Settlements = { "UBER", "BOLT" };

    public static BankMerchantSuggestion Suggest(string? description, decimal signedAmount)
    {
        var name = Normalize(description);
        if (name.Length == 0 || signedAmount == 0m) return new("review", null);
        // Unknown credits, refunds and transfers must not be interpreted as sales.
        if (signedAmount > 0m)
            return !Private.Any(alias => Matches(name, alias)) && Settlements.Any(alias => Matches(name, alias))
                ? new("settlement_review", "platform_settlement") : new("review", null);
        foreach (var (alias, category) in Business)
            if (Matches(name, alias)) return new("likely_business", category);
        if (Private.Any(alias => Matches(name, alias))) return new("likely_private", null);
        return new("review", null);
    }

    private static bool Matches(string name, string alias) =>
        name == alias || name.StartsWith(alias + " ", StringComparison.Ordinal);

    private static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var text = value.Normalize(System.Text.NormalizationForm.FormD);
        var chars = new System.Text.StringBuilder();
        foreach (var c in text)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            chars.Append(char.IsLetterOrDigit(c) ? char.ToUpperInvariant(c) : ' ');
        }
        var result = string.Join(" ", chars.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        // Explicit common bank prefixes only; retain unknown descriptions for review.
        foreach (var prefix in new[] { "KORTKOP ", "KORTBETALNING ", "KORTTRANSAKTION " })
            if (result.StartsWith(prefix, StringComparison.Ordinal)) return result[prefix.Length..];
        return result;
    }
}
