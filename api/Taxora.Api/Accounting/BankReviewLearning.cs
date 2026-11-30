using Taxora.Api.Data;

namespace Taxora.Api.Accounting;

// Conservative organization-local learning from latest explicit reviews.
// Exact descriptions only; never infer business use or fuel type.
public static class BankReviewLearning
{
    public static string Key(string description) => string.Join(" ", description.Trim().ToUpperInvariant()
        .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public static IReadOnlyDictionary<string,BankMerchantSuggestion> Build(
        IEnumerable<(string Description,string Decision,string? Category)> evidence)
    {
        var result=new Dictionary<string,BankMerchantSuggestion>(StringComparer.Ordinal);
        foreach(var group in evidence.GroupBy(x=>Key(x.Description)))
        {
            if(group.Key.Length==0 || group.Count()<2)continue;
            var hints=group.Select(x=>Hint(x.Decision,x.Category)).Distinct().ToArray();
            if(hints.Length==1 && hints[0] is BankMerchantSuggestion hint)result[group.Key]=hint;
        }
        return result;
    }

    private static BankMerchantSuggestion? Hint(string decision,string? category)
    {
        if(decision=="private")return new("likely_private",null);
        if(decision is not ("business" or "mixed"))return null;
        return category switch {
            "fuel" or "petrol" or "diesel"=>new("likely_business","fuel_or_vehicle_purchase"),
            "service"=>new("likely_business","service_or_parts"),
            "charging" or "car_wash" or "tyres" or "parking" or "inspection" or
            "vehicle_tax_or_fee" or "insurance" or "financing" or "telephony" or "reporting_centre"
                =>new("likely_business",category),
            _=>null
        };
    }
}
