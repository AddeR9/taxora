namespace Taxora.Api.Accounting;
public static class BankReviewRules
{
    public static bool IsCategory(string? value) => value is "fuel" or "petrol" or "diesel" or "charging" or "car_wash" or "tyres" or "service" or "parking" or "inspection" or "vehicle_tax_or_fee" or "insurance" or "financing" or "telephony" or "reporting_centre" or "other";
    public static bool Money(decimal value) => value >= 0m && value <= 99999999999999.99m && decimal.Round(value,2)==value;
    // Signed amount is the immutable imported bank value; allocation uses positive SEK.
    public static bool Valid(decimal amount,string? decision,string? category,decimal? businessAmount)
    {
        if (decision is "unreviewed" or "transfer" or "other") return category is null && businessAmount is null;
        if (amount > 0m) return decision == "settlement" && category is null && businessAmount is null;
        if (amount >= 0m) return false;
        if (decision == "private") return category is null && businessAmount == 0m;
        if (!IsCategory(category) || businessAmount is not decimal b || !Money(b)) return false;
        return decision == "business" ? b == -amount : decision == "mixed" && b > 0m && b < -amount;
    }
}
