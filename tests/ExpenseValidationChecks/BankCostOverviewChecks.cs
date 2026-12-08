using System.Text.Json;
using Taxora.Api.Accounting;
using Taxora.Application.Banking;

internal static class BankCostOverviewChecks
{
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("Failed: " + name);
    }

    public static async Task RunAsync()
    {
        var org = Guid.NewGuid();
        var facts = new BankCostFacts(
            [new(2026, 9, 3), new(2025, 12, 1), new(2026, 10, 4)],
            [new(2026, 10, 2, 410.25m), new(2025, 12, 1, 50m)],
            [new(2026, 10, 1, 200.25m)]);
        var source = new FakeSource(facts);
        var overview = new BankCostOverview(source);
        using var cts = new CancellationTokenSource();
        var result = await overview.ExecuteAsync(org, cts.Token);

        Check(source.Organization == org && source.Token == cts.Token, "bank overview forwards scope and cancellation");
        Check(result.SequenceEqual(new BankCostMonth[]
        {
            new("2026-10", 4, 2, 410.25m, 1, 200.25m),
            new("2026-09", 3, 0, 0m, 0, 0m),
            new("2025-12", 1, 1, 50m, 0, 0m)
        }), "bank overview ordering and separate confirmed/linked totals");
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(result, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        var names = json.RootElement[0].EnumerateObject().Select(p => p.Name).ToHashSet();
        Check(names.SetEquals(new[] { "month", "transactionCount", "confirmedCount", "confirmedAmount", "linkedCount", "linkedAmount" }),
            "bank overview response field names unchanged");
        source.Facts = new([], [], []);
        Check((await overview.ExecuteAsync(org, cts.Token)).Count == 0, "empty bank overview");
        Check(typeof(BankCsvImport).Assembly.GetName().Name == "Taxora.Infrastructure" &&
            typeof(BankWorkbookImport).Assembly == typeof(BankCsvImport).Assembly,
            "bank parsers are production infrastructure adapters");
        Check(!typeof(BankCsvImport).Assembly.GetReferencedAssemblies().Any(a => a.Name == "Taxora.Api"),
            "infrastructure must not depend on API");
        Console.WriteLine("Bank cost overview application checks passed.");
    }

    private sealed class FakeSource(BankCostFacts facts) : IBankCostSource
    {
        public BankCostFacts Facts { get; set; } = facts;
        public Guid Organization { get; private set; }
        public CancellationToken Token { get; private set; }

        public Task<BankCostFacts> ReadAsync(Guid organizationId, CancellationToken ct)
        {
            Organization = organizationId;
            Token = ct;
            return Task.FromResult(Facts);
        }
    }
}
