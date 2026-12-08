using Taxora.Api.Accounting;
using Taxora.Application.Documents;

internal static class MonthlyCostOverviewChecks
{
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("Failed: " + name);
    }

    public static async Task RunAsync()
    {
        var org = Guid.NewGuid();
        var revision = Guid.NewGuid();
        var document = new MonthlyCostDocument(Guid.NewGuid(), revision, "sorted", "needs_review",
            "Synthetic supplier", new DateOnly(2026, 9, 25), 410m, "SEK", false,
            new DocumentCostResult(revision, true, false, false, false, null, null, null, 410m));
        // Placement month intentionally differs from document date. Preserve the current
        // preliminary overview until the cash accounting use case replaces it.
        var source = new FakeSource(new(false, [new(new DateOnly(2026, 10, 1), document)]));
        var overview = new MonthlyCostOverview(source, new FixedClock());
        using var cts = new CancellationTokenSource();

        var result = await overview.ExecuteAsync(org, 2026, cts.Token);
        Check(result.Error == MonthlyCostOverviewError.None && result.Months.Count == 12,
            "overview returns all twelve months");
        Check(source.LastRequest == (org, new DateOnly(2026, 1, 1), new DateOnly(2027, 1, 1), 10000, cts.Token),
            "authorized organization, date range, bound and cancellation forwarded");
        Check(result.Months[8].Summary.Total is null && result.Months[9].Month == "2026-10" &&
            result.Months[9].Summary.Total == 410m &&
            result.Months[9].Documents.Single() == new MonthlyCostDocumentStamp(document.Id, revision, "sorted", "needs_review"),
            "preserve placement month and exact document revision");
        Check(result.Months[0].Documents.Count == 0 && result.Months[0].Summary.Total is null,
            "empty month does not invent zero");

        var calls = source.Calls;
        var invalid = await overview.ExecuteAsync(org, 2028, cts.Token);
        Check(invalid.Error == MonthlyCostOverviewError.InvalidYear && invalid.Months.Count == 0 && source.Calls == calls,
            "invalid year rejected before reading data");

        source.Result = new(true, [new(new DateOnly(2026, 10, 1), document)]);
        var overflow = await overview.ExecuteAsync(org, 2026, cts.Token);
        Check(overflow.Error == MonthlyCostOverviewError.DocumentSummaryLimit && overflow.Months.Count == 0,
            "never return partial totals when adapter signals limit");

        source.Result = new(false, Enumerable.Repeat(new MonthlyCostInput(new DateOnly(2026, 10, 1), document), 10001).ToArray());
        overflow = await overview.ExecuteAsync(org, 2026, cts.Token);
        Check(overflow.Error == MonthlyCostOverviewError.DocumentSummaryLimit && overflow.Months.Count == 0,
            "defensive limit even if adapter returns too many rows");

        Check(typeof(MonthlyCostOverview).Assembly.GetName().Name == "Taxora.Application" &&
            !typeof(MonthlyCostOverview).Assembly.GetReferencedAssemblies().Any(a =>
                a.Name is "Taxora.Api" || a.Name?.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) == true ||
                a.Name?.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) == true ||
                a.Name?.StartsWith("Npgsql", StringComparison.Ordinal) == true),
            "application use case has no API or persistence dependency");
        Console.WriteLine("Monthly cost overview application checks passed.");
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 3, 0, 0, 0, TimeSpan.Zero);
    }

    private sealed class FakeSource(MonthlyCostSourceResult result) : IMonthlyCostSource
    {
        public MonthlyCostSourceResult Result { get; set; } = result;
        public int Calls { get; private set; }
        public (Guid Organization, DateOnly Start, DateOnly End, int Maximum, CancellationToken Token) LastRequest { get; private set; }

        public Task<MonthlyCostSourceResult> ReadAsync(Guid organizationId, DateOnly start,
            DateOnly endExclusive, int maximumDocuments, CancellationToken ct)
        {
            Calls++;
            LastRequest = (organizationId, start, endExclusive, maximumDocuments, ct);
            return Task.FromResult(Result);
        }
    }
}
