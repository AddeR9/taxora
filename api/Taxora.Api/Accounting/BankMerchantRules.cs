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
        var name = MerchantIdentityPolicy.Normalize(description);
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

    private static bool Matches(string name, string alias) => MerchantIdentityPolicy.Matches(name, alias);
}
