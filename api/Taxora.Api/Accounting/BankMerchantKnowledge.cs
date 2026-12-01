namespace Taxora.Api.Accounting;

// Shared curated public merchant aliases. Never populate from customer descriptions automatically.
internal static class BankMerchantKnowledge
{
    internal static readonly (string Alias, string Category)[] Business =
    {
        ("CIRCLE K", "fuel_or_vehicle_purchase"), ("OKQ8", "fuel_or_vehicle_purchase"),
        ("PREEM", "fuel_or_vehicle_purchase"), ("ST1", "fuel_or_vehicle_purchase"),
        ("CIRCKEL K", "fuel_or_vehicle_purchase"), ("CIRCLEK", "fuel_or_vehicle_purchase"), ("OK Q8", "fuel_or_vehicle_purchase"),
        ("INGO", "fuel_or_vehicle_purchase"), ("TANKA", "fuel_or_vehicle_purchase"), ("GULF", "fuel_or_vehicle_purchase"), ("DIN X", "fuel_or_vehicle_purchase"), ("DINX", "fuel_or_vehicle_purchase"), ("SHELL", "fuel_or_vehicle_purchase"),
        ("GLIMRA", "car_wash"), ("WASH WORLD", "car_wash"), ("DACKIA", "tyres"), ("DAECKIA", "tyres"), ("VIANOR", "tyres"), ("EUROMASTER", "tyres"),
        ("MEKONOMEN", "service_or_parts"), ("EASYPARK", "parking"), ("AIMO PARK", "parking"),
        ("BILPROVNINGEN", "inspection"), ("BESIKTA", "inspection"), ("OPUS BILPROVNING", "inspection"),
        ("TRANSPORTSTYRELSEN", "vehicle_tax_or_fee"), ("TOYOTA FINANS", "financing"),
        ("COMVIQ", "telephony"), ("TELIA", "telephony"), ("TELENOR", "telephony"), ("TELE2", "telephony"), ("AKARNET", "reporting_centre"),
        ("PROTECTOR FORSAKRING", "insurance"), ("IF FORSAKRING", "insurance"), ("FOLKSAM", "insurance"), ("TRYGG HANSA", "insurance"), ("LANSFORSAKRINGAR", "insurance"),
        ("VATTENFALL INCHARGE", "charging"), ("MER SWEDEN", "charging"), ("IONITY", "charging")
    };
}
