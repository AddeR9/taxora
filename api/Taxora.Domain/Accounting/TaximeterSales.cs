using Taxora.Api.Accounting;

namespace Taxora.Domain.Accounting;

// How the passenger paid, as recorded by the taximeter. A platform channel is a receivable on that platform.
public enum TaximeterPaymentChannel { Cash = 1, Card = 2, Swish = 3, Invoice = 4, Platform = 5 }

public sealed record TaximeterChannelSales(TaximeterPaymentChannel Channel, TaxiIncomeProvider? Platform, decimal Gross, int Trips);
public sealed record TaximeterVatRate(decimal Percent, decimal Gross, decimal Net, decimal Vat, int Trips);
// A payment type the adapter could not place in a channel. It is kept, never guessed.
// Code is the central's original sub-code (e.g. Åkarnet's platform code) so new platforms can be identified.
public sealed record TaximeterUnmapped(string Label, string? Code, decimal Gross, int Trips);
// A figure in the report that its own detail rows do not support.
public sealed record TaximeterDeviation(string Code, decimal Reported, decimal Calculated, int Count);

// Fares from one taximeter central for one month. Tips and no-show fees are not sales.
public sealed record TaximeterSalesSummary(TaxiIncomeProvider Source, DateOnly Month, string ParserVersion,
    IReadOnlyList<TaximeterChannelSales> Channels, IReadOnlyList<TaximeterVatRate> VatRates,
    IReadOnlyList<TaximeterUnmapped> Unmapped, decimal Tips, int ExcludedNoShows, IReadOnlyList<TaximeterDeviation> Deviations)
{
    public decimal Gross => Channels.Sum(c => c.Gross) + Unmapped.Sum(u => u.Gross);
    public decimal Net => VatRates.Sum(r => r.Net);
    public decimal Vat => VatRates.Sum(r => r.Vat);
    public int Trips => Channels.Sum(c => c.Trips) + Unmapped.Sum(u => u.Trips);
}

public enum TaximeterSalesState { Ready, NeedsReview, Invalid }
public sealed record TaximeterSalesAssessment(TaximeterSalesState State, IReadOnlyList<string> Issues);

// Provider-neutral checks on what a taximeter adapter read. It never assigns a channel or an account.
public static class TaximeterSalesPolicy
{
    public const decimal TaxiVatPercent = 6m;

    public static TaximeterSalesAssessment Assess(TaximeterSalesSummary s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var invalid = new List<string>();
        var review = new List<string>();
        if (!TaxiIncomeSources.IsTaximeter(s.Source)) invalid.Add("source_not_taximeter");
        if (s.Month == default || s.Month.Day != 1) invalid.Add("invalid_month");
        if (string.IsNullOrWhiteSpace(s.ParserVersion)) invalid.Add("missing_parser_version");
        if (s.Channels.Any(c => !Money(c.Gross) || c.Trips < 0) || s.Unmapped.Any(u => !Money(u.Gross) || u.Trips < 0) ||
            s.VatRates.Any(r => !Money(r.Gross) || !Money(r.Net) || !Money(r.Vat) || r.Trips < 0) ||
            !Money(s.Tips) || s.ExcludedNoShows < 0 ||
            s.Deviations.Any(d => string.IsNullOrWhiteSpace(d.Code) || !Money(Math.Abs(d.Reported)) || !Money(Math.Abs(d.Calculated)) || d.Count < 1))
            invalid.Add("invalid_amounts");
        if (s.Channels.Any(c => (c.Channel == TaximeterPaymentChannel.Platform) !=
                (c.Platform is { } p && TaxiIncomeSources.IsPlatform(p))))
            invalid.Add("invalid_platform_channel");
        if (s.Channels.GroupBy(c => (c.Channel, c.Platform)).Any(g => g.Count() > 1)) invalid.Add("duplicate_channel");
        if (s.VatRates.Any(r => r.Net + r.Vat != r.Gross)) invalid.Add("vat_does_not_add_up");
        if (s.VatRates.Sum(r => r.Gross) != s.Gross) invalid.Add("channels_do_not_match_vat_total");
        // Per-trip rounding in the taximeter may differ from rounding the monthly total.
        if (s.VatRates.Any(r => Math.Abs(r.Vat - decimal.Round(r.Gross * r.Percent / (100m + r.Percent), 2,
                MidpointRounding.AwayFromZero)) > Math.Max(0.01m, 0.01m * r.Trips)))
            invalid.Add("vat_rate_mismatch");
        if (s.Gross <= 0m && s.Unmapped.Count == 0) review.Add("no_sales");
        if (s.Unmapped.Count > 0) review.Add("unmapped_payment_type");
        if (s.Deviations.Count > 0) review.Add("report_deviation");
        if (s.Tips != 0m) review.Add("tips_reported");
        if (s.VatRates.Any(r => r.Percent != TaxiVatPercent)) review.Add("non_taxi_vat_rate");
        if (invalid.Count > 0) return new(TaximeterSalesState.Invalid, invalid.Concat(review).ToArray());
        return review.Count > 0 ? new(TaximeterSalesState.NeedsReview, review) : new(TaximeterSalesState.Ready, []);
    }

    private static bool Money(decimal value) => ExpensePostingPolicy.IsValidMoney(value);
}
