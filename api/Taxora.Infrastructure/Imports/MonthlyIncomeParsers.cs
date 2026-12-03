using System.Globalization;
using System.Text.RegularExpressions;

namespace Taxora.Api.Accounting;

internal static class IncomeText
{
    internal static string Normalize(string text) => Regex.Replace(text.Replace('\u00a0', ' ').Replace('\u202f', ' '), @"[ \t]+", " ");
    internal static decimal? Amount(string text, string label, string unit = "kr")
    {
        var matches = Regex.Matches(text, @"(?<![\p{L}\p{N}])" + Regex.Escape(label) + @"\s+([0-9][0-9 ]*,[0-9]{2})\s*" + Regex.Escape(unit) + @"\b", RegexOptions.IgnoreCase);
        return matches.Count == 1 && decimal.TryParse(matches[0].Groups[1].Value.Replace(" ", ""), NumberStyles.AllowDecimalPoint, CultureInfo.GetCultureInfo("sv-SE"), out var value) ? value : null;
    }
    internal static decimal? Distance(string text, string label)
    {
        var m = Regex.Match(text, Regex.Escape(label) + @"\s+([0-9][0-9 .,]*)\s*km\b", RegexOptions.IgnoreCase);
        return m.Success && decimal.TryParse(m.Groups[1].Value.Trim().Replace(" ", "").Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ? value : null;
    }
    internal static DateOnly? Month(string year, string month) =>
        int.TryParse(year, out var y) && int.TryParse(month, out var m) && y is >= 2000 and <= 9999 && m is >= 1 and <= 12 ? new DateOnly(y, m, 1) : null;
    internal static DateOnly End(DateOnly start) => new(start.Year, start.Month, DateTime.DaysInMonth(start.Year, start.Month));
}

public sealed class UberMonthlySummaryParser : IIncomeStatementParser
{
    public IncomeStatement? Parse(string text)
    {
        text = IncomeText.Normalize(text);
        var period = Regex.Match(text, @"Skattesammanfattning för perioden\s+(\d{4})/(\d{1,2})", RegexOptions.IgnoreCase);
        if (!period.Success || !text.Contains("Serviceavgift för Uber-resor", StringComparison.OrdinalIgnoreCase)) return null;
        var start = IncomeText.Month(period.Groups[1].Value, period.Groups[2].Value);
        // Footnote marker is optional and must not consume any amount digits.
        var gross = IncomeText.Amount(text, "Brutto: inkört belopp (inklusive Ubers serviceavgift) 1") ??
                    IncomeText.Amount(text, "Brutto: inkört belopp (inklusive Ubers serviceavgift)");
        var fee = IncomeText.Amount(text, "Serviceavgift för Uber-resor");
        var vat = IncomeText.Amount(text, "Moms på transport");
        if (start is null || gross is null || fee is null || vat is null || vat > gross) return null;
        var totals = Regex.Matches(text, @"\bTotalbelopp\s+([0-9][0-9 ]*,[0-9]{2})\s*kr", RegexOptions.IgnoreCase);
        var other = IncomeText.Amount(text, "Diverse");
        var incentive = IncomeText.Amount(text, "Rekommendationsersättning / Förarincitament");
        if (totals.Count != 2 || other is null || incentive is null) return null;
        var amounts = totals.Select(m => decimal.Parse(m.Groups[1].Value.Replace(" ", ""), CultureInfo.GetCultureInfo("sv-SE"))).Order().ToArray();
        if (!amounts.SequenceEqual(new[] { gross.Value, other.Value + incentive.Value }.Order())) return null;
        return new("uber", start.Value, IncomeText.End(start.Value), "SEK", gross.Value, null,
            IncomeText.Amount(text, "Rekommendationsersättning / Förarincitament"), IncomeText.Amount(text, "Diverse"),
            fee.Value, vat.Value, IncomeText.Amount(text, "Moms på Uber-serviceavgift"), null,
            IncomeText.Distance(text, "Kilometer på resa"), "2", gross.Value);
    }
}

public sealed class BoltMonthlySummaryParser : IIncomeStatementParser
{
    public IncomeStatement? Parse(string text)
    {
        text = IncomeText.Normalize(text);
        var period = Regex.Match(text, @"Månadssammanfattning för perioden\s+(\d{2})\.(\d{2})\.(\d{4})\s*-\s*(\d{2})\.(\d{2})\.(\d{4})", RegexOptions.IgnoreCase);
        if (!period.Success || !text.Contains("Bolts avgift efter avdrag", StringComparison.OrdinalIgnoreCase)) return null;
        var start = IncomeText.Month(period.Groups[3].Value, period.Groups[2].Value);
        if (start is null || period.Groups[1].Value != "01" || period.Groups[2].Value != period.Groups[5].Value ||
            period.Groups[3].Value != period.Groups[6].Value || period.Groups[4].Value != IncomeText.End(start.Value).Day.ToString("D2")) return null;
        var cash = IncomeText.Amount(text, "Resekostnad (kontant)");
        var app = IncomeText.Amount(text, "Resekostnad (appbetalning)");
        var fee = IncomeText.Amount(text, "Bolts avgift efter avdrag");
        // Accept an explicit VAT total on the heading line or the next row.
        // Capture the number directly, never search unrelated totals.
        var vatMatch = Regex.Match(text, @"MOMSUPPDELNING[ \t]*(?:\r?\n[ \t]*)?(?:Bolts avgift efter avdrag[ \t]+[0-9][0-9 ]*,[0-9]{2}[ \t]*kr[ \t]+)?TOTALT[ \t]+([0-9][0-9 ]*,[0-9]{2})[ \t]*kr\b", RegexOptions.IgnoreCase);
        decimal? vat = vatMatch.Success && decimal.TryParse(vatMatch.Groups[1].Value.Replace(" ", ""), NumberStyles.AllowDecimalPoint, CultureInfo.GetCultureInfo("sv-SE"), out var vatValue) ? vatValue : null;
        if (cash is null || app is null || fee is null || vat is null || vat > cash + app) return null;
        var tips = IncomeText.Amount(text, "Dricks");
        var cancellation = IncomeText.Amount(text, "Avbokningsavgift");
        var toll = IncomeText.Amount(text, "Vägtullsavgift");
        var booking = IncomeText.Amount(text, "Bokningsavgift");
        if (tips is null || cancellation is null || toll is null || booking is null) return null;
        var fareTotal = cash.Value + app.Value + tips.Value + cancellation.Value + toll.Value + booking.Value;
        var totals = Regex.Matches(text, @"\bTOTALT\s+([0-9][0-9 ]*,[0-9]{2})\s*kr", RegexOptions.IgnoreCase);
        if (!totals.Any(m => decimal.TryParse(m.Groups[1].Value.Replace(" ", ""), NumberStyles.AllowDecimalPoint, CultureInfo.GetCultureInfo("sv-SE"), out var total) && total == fareTotal)) return null;
        var count = Regex.Match(text, @"Antal slutförda resor\s+(\d+)", RegexOptions.IgnoreCase);
        int? trips = count.Success && int.TryParse(count.Groups[1].Value, out var n) ? n : null;
        return new("bolt", start.Value, IncomeText.End(start.Value), "SEK", cash.Value + app.Value,
            IncomeText.Amount(text, "Dricks"), IncomeText.Amount(text, "Bonusar"), IncomeText.Amount(text, "Andra ersättningar"),
            fee.Value, vat.Value, null, trips, IncomeText.Distance(text, "Körsträcka under resa"), "2", fareTotal);
    }
}
