namespace Taxora.Api.Accounting;

// One curated public merchant registry. Bank triage categories and identity
// proposals have separate semantics; a shared name proves neither ownership
// nor business use. Null identity retains previous exact-text matching.
internal static class BankMerchantKnowledge
{
    private static readonly (string Alias, string Category, string? Identity)[] Entries =
    {
        ("CIRCLE K", "fuel_or_vehicle_purchase", "CIRCLE K"),
        ("OKQ8", "fuel_or_vehicle_purchase", "OKQ8"),
        ("PREEM", "fuel_or_vehicle_purchase", "PREEM"),
        ("ST1", "fuel_or_vehicle_purchase", "ST1"),
        ("CIRCKEL K", "fuel_or_vehicle_purchase", "CIRCLE K"),
        ("CIRCLEK", "fuel_or_vehicle_purchase", "CIRCLE K"),
        ("OK Q8", "fuel_or_vehicle_purchase", "OKQ8"),
        ("INGO", "fuel_or_vehicle_purchase", "INGO"),
        ("TANKA", "fuel_or_vehicle_purchase", "TANKA"),
        ("GULF", "fuel_or_vehicle_purchase", "GULF"),
        ("DIN X", "fuel_or_vehicle_purchase", "DIN X"),
        ("DINX", "fuel_or_vehicle_purchase", "DIN X"),
        ("SHELL", "fuel_or_vehicle_purchase", "SHELL"),
        ("GLIMRA", "car_wash", "GLIMRA"),
        ("WASH WORLD", "car_wash", "WASH WORLD"),
        ("DACKIA", "tyres", "DACKIA"),
        ("DAECKIA", "tyres", null),
        ("VIANOR", "tyres", "VIANOR"),
        ("EUROMASTER", "tyres", "EUROMASTER"),
        ("MEKONOMEN", "service_or_parts", "MEKONOMEN"),
        ("EASYPARK", "parking", "EASYPARK"),
        ("AIMO PARK", "parking", "AIMO PARK"),
        ("BILPROVNINGEN", "inspection", null),
        ("BESIKTA", "inspection", null),
        ("OPUS BILPROVNING", "inspection", null),
        ("TRANSPORTSTYRELSEN", "vehicle_tax_or_fee", null),
        ("TOYOTA FINANS", "financing", "TOYOTA FINANS"),
        ("COMVIQ", "telephony", "COMVIQ"),
        ("TELIA", "telephony", "TELIA"),
        ("TELENOR", "telephony", "TELENOR"),
        ("TELE2", "telephony", "TELE2"),
        ("AKARNET", "reporting_centre", "AKARNET"),
        ("PROTECTOR FORSAKRI", "insurance", "PROTECTOR FORSAKRING"),
        ("PROTECTOR FORSAKRING", "insurance", "PROTECTOR FORSAKRING"),
        ("PROTECTOR FORSIKRING", "insurance", "PROTECTOR FORSAKRING"),
        ("IF FORSAKRING", "insurance", null),
        ("FOLKSAM", "insurance", "FOLKSAM"),
        ("TRYGG HANSA", "insurance", "TRYGG HANSA"),
        ("LANSFORSAKRINGAR", "insurance", null),
        ("VATTENFALL INCHARGE", "charging", null),
        ("MER SWEDEN", "charging", null),
        ("IONITY", "charging", "IONITY"),
    };

    internal static readonly (string Alias, string Category)[] Business =
        Entries.Select(x => (x.Alias, x.Category)).ToArray();

    // The same merchant taxonomy is used for bank triage and document proposals.
    internal static string? CategoryFor(string normalizedName)
    {
        foreach (var (alias, category) in Business)
            if (MerchantIdentityPolicy.Matches(normalizedName, alias)) return category;
        return null;
    }

    internal static readonly (string Alias, string Key)[] Identities =
        Entries.Where(x => x.Identity is not null).Select(x => (x.Alias, x.Identity!)).ToArray();
}
