namespace Taxora.Api.Accounting;

// Triage only. Neither business use, deductibility, VAT nor ledger posting is established by a merchant name.
public sealed record BankMerchantSuggestion(string Queue, string? Category);
public static class BankMerchantRules
{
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
        foreach (var (alias, category) in BankMerchantKnowledge.Business)
            if (Matches(name, alias)) return new("likely_business", category);
        if (Private.Any(alias => Matches(name, alias))) return new("likely_private", null);
        return new("review", null);
    }

    // Admin-curated public aliases are exact matches and can only extend unknown merchants.
    public static string? PublicAlias(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 80 || value.Any(c => !char.IsLetter(c) && c != ' ' && c != '-' && c != '.')) return null;
        var alias = Normalize(value);
        return alias.Length >= 4 && alias.Count(char.IsLetter) >= 4 &&
            alias is not ("SWISH" or "KORTKOP" or "KORTBETALNING" or "KORTTRANSAKTION" or "OVERFORING" or "BANKGIRO" or "PLUSGIRO" or "AUTOGIRO" or "BETALNING" or "FAKTURA")
            && Suggest(alias, -1m).Queue == "review" && Suggest(alias, 1m).Queue == "review" ? alias : null;
    }

    public static bool PublicCategory(string? category) => category is
        "fuel_or_vehicle_purchase" or "charging" or "car_wash" or "tyres" or "service_or_parts" or
        "parking" or "inspection" or "vehicle_tax_or_fee" or "insurance" or "financing" or "telephony" or "reporting_centre";

    public static BankMerchantSuggestion? SharedSuggestion(string? description, decimal amount, IReadOnlyDictionary<string,string> approved)
    {
        if (amount >= 0 || Suggest(description, amount).Queue != "review") return null;
        return approved.TryGetValue(Normalize(description), out var category) && PublicCategory(category)
            ? new("likely_business", category) : null;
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
