namespace Taxora.Domain.Accounting;

// A taximeter central records every fare and its payment channel; it is the primary sales source.
// A ride-hailing platform mediates payment for some fares; its reports settle and reconcile, never add sales.
public enum TaxiIncomeSourceRole { TaximeterCentral = 1, RideHailingPlatform = 2 }

public sealed record TaxiIncomeSourceInfo(TaxiIncomeProvider Provider, string Key, string DisplayName, TaxiIncomeSourceRole Role);

// The only place that knows which concrete providers exist. Business rules ask for the role.
public static class TaxiIncomeSources
{
    public static IReadOnlyList<TaxiIncomeSourceInfo> All { get; } =
    [
        new(TaxiIncomeProvider.Akarnet, "akarnet", "Åkarnet", TaxiIncomeSourceRole.TaximeterCentral),
        new(TaxiIncomeProvider.Uber, "uber", "Uber", TaxiIncomeSourceRole.RideHailingPlatform),
        new(TaxiIncomeProvider.Bolt, "bolt", "Bolt", TaxiIncomeSourceRole.RideHailingPlatform),
        new(TaxiIncomeProvider.Cabman, "cabman", "Cabman", TaxiIncomeSourceRole.TaximeterCentral)
    ];

    public static TaxiIncomeSourceInfo? Find(TaxiIncomeProvider provider) => All.FirstOrDefault(s => s.Provider == provider);

    public static TaxiIncomeSourceInfo? FindKey(string? key) =>
        key is null ? null : All.FirstOrDefault(s => string.Equals(s.Key, key.Trim(), StringComparison.OrdinalIgnoreCase));

    public static bool IsPlatform(TaxiIncomeProvider provider) => Find(provider)?.Role == TaxiIncomeSourceRole.RideHailingPlatform;

    public static bool IsTaximeter(TaxiIncomeProvider provider) => Find(provider)?.Role == TaxiIncomeSourceRole.TaximeterCentral;

    public static string Key(TaxiIncomeProvider provider) => Find(provider)?.Key ?? "unknown";

    // Platform documents are stored with the platform's display name as supplier.
    public static TaxiIncomeSourceInfo? PlatformBySupplier(string? supplier) =>
        FindKey(supplier) is { Role: TaxiIncomeSourceRole.RideHailingPlatform } platform ? platform : null;
}
