using Taxora.Api.Accounting;
using Taxora.Domain.Accounting;

internal static class TaxiIncomeSourceChecks
{
    internal static void Run()
    {
        static void Check(bool ok, string name)
        {
            if (!ok) throw new Exception("Taxi income sources: " + name);
        }
        Check((int)TaxiIncomeProvider.Akarnet == 0 && (int)TaxiIncomeProvider.Uber == 1 &&
            (int)TaxiIncomeProvider.Bolt == 2 && (int)TaxiIncomeProvider.Cabman == 3, "persisted provider values never change");
        Check(Enum.GetValues<TaxiIncomeProvider>().All(p => TaxiIncomeSources.Find(p) is not null), "every provider is catalogued");
        Check(TaxiIncomeSources.All.Select(s => s.Key).Distinct().Count() == TaxiIncomeSources.All.Count, "keys are unique");
        Check(TaxiIncomeSources.IsTaximeter(TaxiIncomeProvider.Akarnet) && TaxiIncomeSources.IsTaximeter(TaxiIncomeProvider.Cabman),
            "taximeter centrals");
        Check(TaxiIncomeSources.IsPlatform(TaxiIncomeProvider.Uber) && TaxiIncomeSources.IsPlatform(TaxiIncomeProvider.Bolt) &&
            !TaxiIncomeSources.IsPlatform(TaxiIncomeProvider.Cabman), "ride-hailing platforms");
        Check(TaxiIncomeSources.FindKey(" UBER ")?.Provider == TaxiIncomeProvider.Uber && TaxiIncomeSources.FindKey("x") is null, "key lookup");
        Check(TaxiIncomeSources.PlatformBySupplier("Bolt")?.Provider == TaxiIncomeProvider.Bolt &&
            TaxiIncomeSources.PlatformBySupplier("Cabman") is null, "only platforms map from a supplier");
        Check(TaxiIncomeSources.Key(TaxiIncomeProvider.Cabman) == "cabman" && TaxiIncomeSources.Key((TaxiIncomeProvider)99) == "unknown", "keys");
        var origin = new TaxiIncomeReportOrigin(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var statement = new IncomeStatement("cabman", new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), "SEK",
            100m, null, null, null, 10m, 6m, null, null, null, "test");
        Check(TaxiIncomeReportPolicy.FromPlatform(origin, statement).Error == TaxiIncomeReportError.UnsupportedProvider,
            "a taximeter central is never read as a platform statement");
        Console.WriteLine("Taxi income source catalog checks passed.");
    }
}
