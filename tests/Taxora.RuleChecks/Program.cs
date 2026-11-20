using Taxora.Api.Reports;
using Taxora.Api.ReportingCenters;

static void Equal<T>(T actual, T expected, string message)
{
    if (!Equals(actual, expected))
        throw new Exception($"{message}: expected {expected}, got {actual}");
}

var november = new DateTimeOffset(2026, 11, 20, 19, 0, 0, TimeSpan.FromHours(1));
Equal(ReportMonth.LatestClosedMonth(november), new DateOnly(2026, 10, 1), "November latest");
Equal(ReportMonth.InUserWindow(new DateOnly(2025, 11, 1), november), true, "Oldest allowed");
Equal(ReportMonth.InUserWindow(new DateOnly(2025, 10, 1), november), false, "Older than 12 months");
Equal(ReportMonth.InUserWindow(new DateOnly(2026, 10, 1), november), true, "Newest allowed");
Equal(ReportMonth.InUserWindow(new DateOnly(2026, 11, 1), november), false, "Current month blocked");

Equal(ReportMonth.LatestClosedMonth(
    new DateTimeOffset(2027, 1, 1, 0, 15, 0, TimeSpan.FromHours(1))),
    new DateOnly(2026, 12, 1), "Year change");

Equal(ReportMonth.LatestClosedMonth(
    new DateTimeOffset(2026, 10, 31, 23, 30, 0, TimeSpan.Zero)),
    new DateOnly(2026, 10, 1), "Swedish midnight transition");

if (!ReportMonth.TryParse("2026-10", out var date) || date != new DateOnly(2026, 10, 1))
    throw new Exception("Valid year-month rejected");

foreach (var bad in new[] { "2026-00", "2026-13", "2026-10-01", "2026-1", "2026/10",
    "../2026-10", "", "1234-10", "2026-11;DROP TABLE" })
    if (ReportMonth.TryParse(bad, out _))
        throw new Exception($"Invalid period accepted: {bad}");

Equal(ReportingCenterCatalog.Exists("akarnet"), true, "Åkarnet available in provider catalog");
Equal(ReportingCenterCatalog.Exists("novacab"), true, "Novacab available in provider catalog");
Equal(ReportingCenterCatalog.Exists("fake-provider"), false, "Unknown center blocked");
Equal(ReportingCenterCatalog.All.Single(p => p.Id == "novacab").CanPrepareConnection, false,
    "No fake Novacab connection workflow");
Equal(ReportingCenterCatalog.All.Select(p => p.Id).Distinct().Count(),
    ReportingCenterCatalog.All.Length, "Provider IDs unique");

Console.WriteLine("12-month, Swedish-time and reporting-center catalog checks passed.");
