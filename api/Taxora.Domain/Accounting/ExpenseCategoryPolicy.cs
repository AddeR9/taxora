namespace Taxora.Api.Accounting;

// Built-in accounting capabilities only. Local expense types never grant these capabilities.
public static class ExpenseCategoryPolicy
{
    private sealed record Entry(string Id,string Label,string? Account,bool OwnerOverride=false);
    private static readonly Entry[] BuiltIns =
    [
        new("fuel","Drivmedel","5611",true),
        new("vehicle_insurance","Bilförsäkring","5612",true),
        new("vehicle_repair","Bilservice och reparation","5613",true),
        new("vehicle_tax_or_fee","Fordonsskatt och avgift","5612",true),
        new("congestion_tax","Trängselskatt","5616",true),
        new("mobile_phone","Mobiltelefon","6212",true),
        new("accounting_service","Redovisningstjänster","6530",true),
        new("vehicle_lease","Leasing","5615"),
        new("vehicle_wash","Biltvätt",null)
    ];

    public static IReadOnlyDictionary<string,string> ManualLabels {get;} =
        BuiltIns.Append(new Entry("unknown","Övrigt / manuell kontering",null))
            .ToDictionary(x=>x.Id,x=>x.Label,StringComparer.Ordinal).AsReadOnly();
    public static IReadOnlyList<string> AnalysisIds {get;} =
        Array.AsReadOnly(ManualLabels.Keys.Append("complex").ToArray());
    internal static IReadOnlyList<string> OwnerIds {get;} =
        Array.AsReadOnly(BuiltIns.Where(x=>x.OwnerOverride).Select(x=>x.Id).ToArray());

    public static string? SuggestedAccount(string? category) => BuiltIns.FirstOrDefault(x=>x.Id==category)?.Account;
    public static bool IsManualCorrectionCategory(string? category) => category != null && ManualLabels.ContainsKey(category);
    public static bool IsDisplayOnly(string? category) => BuiltIns.Any(x=>x.Id==category && x.Account==null);
}
