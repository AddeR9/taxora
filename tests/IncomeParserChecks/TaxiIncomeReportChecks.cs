using Taxora.Api.Accounting;
using Taxora.Domain.Accounting;

internal static class TaxiIncomeReportChecks
{
    private static void Check(bool condition, string label)
    { if (!condition) throw new Exception("Failed: " + label); }

    public static void Run(IncomeStatement uber, IncomeStatement bolt)
    {
        var origin = new TaxiIncomeReportOrigin(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var month = new DateOnly(2024, 7, 1);
        var a = TaxiIncomeReportPolicy.FromAkarnet(origin, month, 1060m, 1000m, 60m, 140m);
        Check(a.Error == TaxiIncomeReportError.None &&
            a.Report is { Provider: TaxiIncomeProvider.Akarnet, Amounts: { GrossFare: 1060m,
                FareNet: 1000m, ReportedFareVat: 60m, BomGross: 140m, PlatformFee: null,
                Tips: null, ReportedFareTotal: null } }, "Åkarnet paid fare and BOM separated");
        Check(a.Report!.Origin == origin && a.Report.Month == month &&
            a.Report.SourceVersion == TaxiIncomeReportPolicy.RuleVersion, "Åkarnet source identity retained");
        Check(TaxiIncomeReportPolicy.FromAkarnet(origin, month, 0m, 0m, 0m, 0m)
            .Report?.Amounts.GrossFare == 0m, "explicit empty report distinct from missing report");
        Check(TaxiIncomeReportPolicy.FromAkarnet(origin, month, 1060m, 1000m, 59.99m, 0m)
            is { Error: TaxiIncomeReportError.InvalidAmounts, Report: null }, "unbalanced source not silently adjusted");
        Check(TaxiIncomeReportPolicy.FromAkarnet(origin, month, 1060m, 1000m, 60m, -1m)
            .Error == TaxiIncomeReportError.InvalidAmounts, "negative BOM excluded from initial scope");
        Check(TaxiIncomeReportPolicy.FromAkarnet(origin, month.AddDays(1), 0m, 0m, 0m, 0m)
            .Error == TaxiIncomeReportError.InvalidPeriod, "report must use month start");

        var u = TaxiIncomeReportPolicy.FromPlatform(origin, uber);
        Check(u.Error == TaxiIncomeReportError.None && u.Report is { Provider: TaxiIncomeProvider.Uber,
            Amounts: { GrossFare: 21400m, ReportedFareVat: 1147.03m, PlatformFee: 5125.59m,
                OtherIncome: 460m, Incentives: 420m, Tips: null, FareNet: null, BomGross: null } },
            "production Uber parser amounts preserved without net or payout inference");
        Check(u.Report!.Origin == origin && u.Report.SourceVersion == uber.ParserVersion &&
            u.Report.Month == uber.PeriodStart, "platform source provenance and period retained");
        var boltOrigin = origin with { ReportId = Guid.NewGuid(), SourceRevision = Guid.NewGuid() };
        var b = TaxiIncomeReportPolicy.FromPlatform(boltOrigin, bolt);
        Check(b.Error == TaxiIncomeReportError.None && b.Report is { Provider: TaxiIncomeProvider.Bolt,
            Amounts: { GrossFare: 3051m, ReportedFareTotal: 3191m, Tips: 140m,
                PlatformFee: 701.73m, ReportedFareVat: 172.68m, FareNet: null, BomGross: null } },
            "production Bolt parser reported total not added to fare or tips");
        Check(b.Report!.Origin == boltOrigin &&
            b.Report.Amounts.ReportedPlatformVat == bolt.ReportedPlatformVat, "platform VAT remains reported fact");

        foreach (var invalid in new[] { origin with { OrganizationId = Guid.Empty },
            origin with { ReportId = Guid.Empty }, origin with { SourceRevision = Guid.Empty } })
            Check(TaxiIncomeReportPolicy.FromPlatform(invalid, uber).Error == TaxiIncomeReportError.InvalidOrigin &&
                TaxiIncomeReportPolicy.FromAkarnet(invalid, month, 0m, 0m, 0m, 0m)
                    .Error == TaxiIncomeReportError.InvalidOrigin, "all source identities required");

        Check(TaxiIncomeReportPolicy.FromPlatform(origin, uber with { Source = "other" })
            .Error == TaxiIncomeReportError.UnsupportedProvider, "unsupported provider rejected");
        Check(TaxiIncomeReportPolicy.FromPlatform(origin, uber with { Currency = "EUR" })
            .Error == TaxiIncomeReportError.UnsupportedCurrency, "no implicit conversion");
        Check(TaxiIncomeReportPolicy.FromPlatform(origin, bolt with { PeriodEnd = bolt.PeriodEnd.AddDays(-1) })
            .Error == TaxiIncomeReportError.InvalidPeriod, "incomplete leap month rejected");
        Check(TaxiIncomeReportPolicy.FromPlatform(origin, uber with { ParserVersion = "" })
            .Error == TaxiIncomeReportError.MissingParserVersion, "version required");
        foreach (var invalid in new[] { uber with { GrossFare = -1m }, uber with { PlatformFee = 1.001m },
            uber with { ReportedVat = -1m }, uber with { ReportedPlatformVat = -1m },
            uber with { ReportedFareTotal = -1m }, uber with { Tips = -1m }, uber with { OtherIncome = -1m },
            uber with { Incentives = -1m } })
            Check(TaxiIncomeReportPolicy.FromPlatform(origin, invalid)
                is { Error: TaxiIncomeReportError.InvalidAmounts, Report: null }, "invalid money rejected");

        var zero = TaxiIncomeReportPolicy.FromPlatform(origin, uber with { Tips = 0m });
        Check(zero.Report?.Amounts.Tips == 0m && u.Report.Amounts.Tips == null,
            "reported zero distinct from unknown");
        Console.WriteLine("Taxi income report normalization checks passed.");
    }
}
