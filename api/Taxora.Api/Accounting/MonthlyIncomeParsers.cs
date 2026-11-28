using System.Globalization;
using System.Text.RegularExpressions;

namespace Taxora.Api.Accounting;

internal static class IncomeText
{
    internal static string Normalize(string text) => Regex.Replace(text.Replace('\u00a0', ' ').Replace('\u202f', ' '), @"[ \t]+", " ");
    internal static decimal? Amount(string text, string label, string unit = "kr")
    {
        var matches = Regex.Matches(text, Regex.Escape(label) + @"(?:\s+\d(?=\s+\d))?\s+([0-9][0-9 ]*,[0-9]{2})\s*" + Regex.Escape(unit) + @"\b", RegexOptions.IgnoreCase);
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
        return new("uber", start.Value, IncomeText.End(start.Value), "SEK", gross.Value, null,
            IncomeText.Amount(text, "Rekommendationsersättning / Förarincitament"), IncomeText.Amount(text, "Diverse"),
            fee.Value, vat.Value, IncomeText.Amount(text, "Moms på Uber-serviceavgift"), null,
            IncomeText.Distance(text, "Kilometer på resa"), "1");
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
        var vat = IncomeText.Amount(text, "MOMSUPPDELNING TOTALT");
        if (vat is null)
        {
            var match = Regex.Match(text, @"MOMSUPPDELNING[\s\S]{0,250}?TOTALT\s+([0-9][0-9 ]*,[0-9]{2})\s*kr", RegexOptions.IgnoreCase);
            // Do not guess which total belongs to VAT in an interleaved PDF layout.
            if (match.Success && !match.Value.Contains("Bolts avgift", StringComparison.OrdinalIgnoreCase))
                vat = IncomeText.Amount(match.Value, "TOTALT");
        }
        if (cash is null || app is null || fee is null || vat is null || vat > cash + app) return null;
        var count = Regex.Match(text, @"Antal slutförda resor\s+(\d+)", RegexOptions.IgnoreCase);
        int? trips = count.Success && int.TryParse(count.Groups[1].Value, out var n) ? n : null;
        return new("bolt", start.Value, IncomeText.End(start.Value), "SEK", cash.Value + app.Value,
            IncomeText.Amount(text, "Dricks"), IncomeText.Amount(text, "Bonusar"), IncomeText.Amount(text, "Andra ersättningar"),
            fee.Value, vat.Value, null, trips, IncomeText.Distance(text, "Körsträcka under resa"), "1");
    }
}
