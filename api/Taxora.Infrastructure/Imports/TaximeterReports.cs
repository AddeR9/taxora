using System.Globalization;
using System.IO.Compression;
using ExcelDataReader;
using Taxora.Domain.Accounting;

namespace Taxora.Api.Accounting;

// Adapters from taximeter-central exports to the provider-neutral sales summary.
// Central-specific labels and codes stay here; the domain only sees channels.
public static class TaximeterReports
{
    public const string Version = "taximeter-v1";
    private const int MaxBytes = 25 * 1024 * 1024;
    private const int MaxRows = 200_000;

    static TaximeterReports() => System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);

    private sealed record Sheet(string Name, List<object?[]> Rows);

    public static TaxiIncomeProvider? Detect(byte[] bytes)
    {
        try
        {
            var sheets = Load(bytes);
            if (Find(sheets, "Betalningsöversikt") is not null && Find(sheets, "Översikt_moms") is not null) return TaxiIncomeProvider.Cabman;
            var header = sheets.FirstOrDefault()?.Rows.FirstOrDefault();
            return header is not null && new[] { "PaymentType", "VatBrutto", "ShiftStartTime" }
                .All(h => header.Any(c => string.Equals(Text(c), h, StringComparison.OrdinalIgnoreCase)))
                ? TaxiIncomeProvider.Akarnet : null;
        }
        catch (InvalidDataException) { return null; }
    }

    // Cabman names the export "Intäktsrapport för körpass_2026-11-01_2026-11-30"; the sheets carry no period.
    public static DateOnly? CabmanMonthFromFileName(string? fileName)
    {
        var match = System.Text.RegularExpressions.Regex.Match(fileName ?? "", @"(\d{4}-\d{2}-\d{2})_(\d{4}-\d{2}-\d{2})");
        if (!match.Success ||
            !DateOnly.TryParseExact(match.Groups[1].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var from) ||
            !DateOnly.TryParseExact(match.Groups[2].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var to))
            return null;
        return from.Day == 1 && to == from.AddMonths(1).AddDays(-1) ? from : null;
    }

    public static TaximeterSalesSummary ReadCabman(byte[] bytes, DateOnly month)
    {
        var sheets = Load(bytes);
        var payments = Find(sheets, "Betalningsöversikt") ?? throw new InvalidDataException("Missing payment overview");
        var vat = Find(sheets, "Översikt_moms") ?? throw new InvalidDataException("Missing VAT overview");
        var channels = new Dictionary<(TaximeterPaymentChannel, TaxiIncomeProvider?), (decimal Gross, int Trips)>();
        var unmapped = new List<TaximeterUnmapped>();
        var deviations = new List<TaximeterDeviation>();
        void Total(string code, decimal reported, decimal calculated)
        {
            if (reported != calculated) deviations.Add(new(code, reported, calculated, 1));
        }
        decimal tips = 0m, gross = 0m, amount = 0m;
        var trips = 0;
        var totals = Table(payments, ["Typ", "Antal", "Bruttosumma", "Dricks"], (label, cell) =>
        {
            var rowGross = Amount(cell("Bruttosumma"));
            var rowTrips = Count(cell("Antal"));
            tips += Amount(cell("Dricks"));
            amount += Amount(cell("Totalbelopp"));
            gross += rowGross;
            trips += rowTrips;
            if (rowGross == 0m && rowTrips == 0) return;
            if (CabmanChannel(label) is { } key)
            {
                var prior = channels.GetValueOrDefault(key);
                channels[key] = (prior.Gross + rowGross, prior.Trips + rowTrips);
            }
            else unmapped.Add(new(label, null, rowGross, rowTrips));
        }) ?? throw new InvalidDataException("Payment overview has no total row");
        Total("payment_trips_total", Count(totals("Antal")), trips);
        Total("payment_gross_total", Amount(totals("Bruttosumma")), gross);
        Total("payment_tips_total", Amount(totals("Dricks")), tips);
        Total("payment_amount_total", Amount(totals("Totalbelopp")), amount);
        var rates = new List<TaximeterVatRate>();
        var vatTotals = Table(vat, ["Procent", "Bruttosumma", "Nettosumma", "Andel moms", "Antal"], (label, cell) =>
            rates.Add(new(Percent(label), Amount(cell("Bruttosumma")), Amount(cell("Nettosumma")),
                Amount(cell("Andel moms")), Count(cell("Antal"))))) ?? throw new InvalidDataException("VAT overview has no total row");
        Total("vat_gross_total", Amount(vatTotals("Bruttosumma")), rates.Sum(r => r.Gross));
        Total("vat_net_total", Amount(vatTotals("Nettosumma")), rates.Sum(r => r.Net));
        Total("vat_amount_total", Amount(vatTotals("Andel moms")), rates.Sum(r => r.Vat));
        Total("vat_trips_total", Count(vatTotals("Antal")), rates.Sum(r => r.Trips));
        return new(TaxiIncomeProvider.Cabman, month, Version,
            channels.Select(c => new TaximeterChannelSales(c.Key.Item1, c.Key.Item2, c.Value.Gross, c.Value.Trips)).ToArray(),
            rates, unmapped, tips, 0, deviations);
    }

    private static (TaximeterPaymentChannel, TaxiIncomeProvider?)? CabmanChannel(string label)
    {
        var text = Normalize(label);
        if (text.StartsWith("faktura - ", StringComparison.Ordinal))
            return TaxiIncomeSources.FindKey(text["faktura - ".Length..]) is { Role: TaxiIncomeSourceRole.RideHailingPlatform } platform
                ? (TaximeterPaymentChannel.Platform, platform.Provider) : null;
        return Basic(text);
    }

    // Åkarnet (Halda) exports one row per trip. A shift belongs to the month it started.
    // Observed in real exports: Price = VatBrutto + Vat2Brutto on every paid trip, and Price = Waste on a no-show.
    // Extras (luggage, airport …) are surcharges inside the fare. Tips may be on top of Price or outside it,
    // but never inside the VAT lines we book. Discount and Excess have not been seen and are not guessed.
    public static TaximeterSalesSummary ReadAkarnet(byte[] bytes, DateOnly month)
    {
        var sheet = Load(bytes).FirstOrDefault() ?? throw new InvalidDataException("Empty workbook");
        if (sheet.Rows.Count == 0) throw new InvalidDataException("Missing header row");
        var head = sheet.Rows[0].Select((c, i) => (Name: Text(c), i)).Where(h => h.Name.Length > 0)
            .GroupBy(h => h.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().i, StringComparer.OrdinalIgnoreCase);
        if (new[] { "Shift", "ShiftStartTime", "PaymentType", "Price", "VatPercent", "VatNetto", "VatAmount", "VatBrutto" }.Any(h => !head.ContainsKey(h)))
            throw new InvalidDataException("Unknown Åkarnet format");
        var channels = new Dictionary<(TaximeterPaymentChannel, TaxiIncomeProvider?), (decimal Gross, int Trips)>();
        var unmapped = new Dictionary<(string Label, string? Code), (decimal Gross, int Trips)>();
        var rates = new Dictionary<decimal, (decimal Gross, decimal Net, decimal Vat, int Trips)>();
        var deviations = new Dictionary<string, (decimal Reported, decimal Calculated, int Count)>(StringComparer.Ordinal);
        void Deviation(string code, decimal reported, decimal calculated)
        {
            var prior = deviations.GetValueOrDefault(code);
            deviations[code] = (prior.Reported + reported, prior.Calculated + calculated, prior.Count + 1);
        }
        decimal tips = 0m;
        var noShows = 0;
        foreach (var row in sheet.Rows.Skip(1))
        {
            object? Cell(string name) => head.TryGetValue(name, out var i) && i < row.Length ? row[i] : null;
            if (row.All(c => string.IsNullOrWhiteSpace(Text(c)))) continue;
            var start = ShiftStart(Cell("ShiftStartTime"));
            if (new DateOnly(start.Year, start.Month, 1) != month) continue;
            var paymentType = Normalize(Text(Cell("PaymentType")));
            var price = Amount(Cell("Price"));
            var waste = Amount(Cell("Waste"));
            if (paymentType == "bom")
            {
                noShows++;
                if (Math.Abs(price - waste) > RoundingTolerance) Deviation("no_show_amount_mismatch", price, waste);
                continue;
            }
            var lines = new[] { ("VatPercent", "VatNetto", "VatAmount", "VatBrutto"), ("Vat2Percent", "Vat2Netto", "Vat2Amount", "Vat2Brutto") }
                .Select(n => (Percent: Amount(Cell(n.Item1)), Net: Amount(Cell(n.Item2)), Vat: Amount(Cell(n.Item3)), Gross: Amount(Cell(n.Item4))))
                .Where(l => l.Gross != 0m || l.Net != 0m || l.Vat != 0m).ToArray();
            if (paymentType.Length == 0 && lines.Length == 0 && price == 0m) continue;
            if (lines.Any(l => Math.Abs(l.Net + l.Vat - l.Gross) > RoundingTolerance))
                throw new InvalidDataException("Trip VAT does not add up");
            var tripGross = lines.Sum(l => l.Gross);
            var tripTips = Amount(Cell("Tips"));
            tips += tripTips;
            if (Math.Abs(price - tripGross) > RoundingTolerance && (tripTips == 0m || Math.Abs(price - tripGross - tripTips) > RoundingTolerance))
                Deviation("trip_price_mismatch", price, tripGross);
            var extras = AkarnetExtras.Sum(e => Amount(Cell(e)));
            if (extras > tripGross + RoundingTolerance) Deviation("extras_exceed_fare", extras, tripGross);
            var unverified = Math.Abs(Amount(Cell("Discount"))) + Math.Abs(Amount(Cell("Excess")));
            if (unverified != 0m) Deviation("unverified_price_component", unverified, 0m);
            if (waste != 0m) Deviation("waste_on_paid_trip", waste, 0m);
            foreach (var l in lines)
            {
                var prior = rates.GetValueOrDefault(l.Percent);
                rates[l.Percent] = (prior.Gross + l.Gross, prior.Net + l.Net, prior.Vat + l.Vat, prior.Trips + 1);
            }
            var code = Text(Cell("Type"));
            if (AkarnetChannel(paymentType, Normalize(code)) is { } key)
            {
                var prior = channels.GetValueOrDefault(key);
                channels[key] = (prior.Gross + tripGross, prior.Trips + 1);
            }
            else
            {
                var label = Text(Cell("PaymentType")) is { Length: > 0 } t ? t : "Okänd betalning";
                var prior = unmapped.GetValueOrDefault((label, code.Length > 0 ? code : null));
                unmapped[(label, code.Length > 0 ? code : null)] = (prior.Gross + tripGross, prior.Trips + 1);
            }
        }
        // Row amounts are rounded per trip; a summed rate is balanced on its net amount.
        var vatRates = rates.Select(r => (r.Key, Gross: Round(r.Value.Gross), Vat: Round(r.Value.Vat), r.Value.Trips))
            .Select(r => new TaximeterVatRate(r.Key, r.Gross, r.Gross - r.Vat, r.Vat, r.Trips)).ToArray();
        return new(TaxiIncomeProvider.Akarnet, month, Version,
            channels.Select(c => new TaximeterChannelSales(c.Key.Item1, c.Key.Item2, Round(c.Value.Gross), c.Value.Trips)).ToArray(),
            vatRates, unmapped.Select(u => new TaximeterUnmapped(u.Key.Label, u.Key.Code, Round(u.Value.Gross), u.Value.Trips)).ToArray(),
            Round(tips), noShows,
            deviations.Select(d => new TaximeterDeviation(d.Key, Round(d.Value.Reported), Round(d.Value.Calculated), d.Value.Count)).ToArray());
    }

    // The same per-trip rounding allowance as the existing Åkarnet sales calculation.
    private const decimal RoundingTolerance = 0.02m;
    private static readonly string[] AkarnetExtras =
        ["LuggageExtra", "EscortExtra", "StairsExtra", "MedicalExtra", "PreBookingExtra", "InvalidExtra", "AirportExtra", "OtherExtra"];

    // Åkarnet marks platform app payments with a short platform code in "Type".
    private static readonly Dictionary<string, string> AkarnetPlatformCodes = new(StringComparer.Ordinal) { ["ube"] = "uber", ["bol"] = "bolt" };

    private static (TaximeterPaymentChannel, TaxiIncomeProvider?)? AkarnetChannel(string paymentType, string type)
    {
        if (paymentType == "appbetalning")
            return AkarnetPlatformCodes.TryGetValue(type, out var key) &&
                TaxiIncomeSources.FindKey(key) is { Role: TaxiIncomeSourceRole.RideHailingPlatform } platform
                ? (TaximeterPaymentChannel.Platform, platform.Provider) : null;
        return Basic(paymentType);
    }

    private static (TaximeterPaymentChannel, TaxiIncomeProvider?)? Basic(string text) => text switch
    {
        "kontant" or "kontanter" => (TaximeterPaymentChannel.Cash, null),
        "pin" or "kort" or "kortbetalning" or "kreditkort" or "bankkort" => (TaximeterPaymentChannel.Card, null),
        "swish" => (TaximeterPaymentChannel.Swish, null),
        "faktura" => (TaximeterPaymentChannel.Invoice, null),
        _ => null
    };

    // Rows under a header until the "Totalt" row; returns an accessor for the total row.
    private static Func<string, object?>? Table(Sheet sheet, string[] columns, Action<string, Func<string, object?>> row)
    {
        var headerAt = sheet.Rows.FindIndex(r => columns.All(c => r.Any(v => Normalize(Text(v)) == Normalize(c))));
        if (headerAt < 0) throw new InvalidDataException("Unknown " + sheet.Name + " layout");
        var head = sheet.Rows[headerAt];
        int Index(string name) => Array.FindIndex(head, v => Normalize(Text(v)) == Normalize(name));
        foreach (var r in sheet.Rows.Skip(headerAt + 1))
        {
            object? Cell(string name) => Index(name) is var i and >= 0 && i < r.Length ? r[i] : null;
            var label = Text(r.FirstOrDefault());
            if (label.Length == 0) continue;
            if (Normalize(label) == "totalt") return Cell;
            row(label, Cell);
        }
        return null;
    }

    private static List<Sheet> Load(byte[] bytes)
    {
        if (bytes.Length is 0 or > MaxBytes) throw new InvalidDataException("Invalid report size");
        using var stream = new MemoryStream(bytes, writable: false);
        if (bytes.AsSpan().StartsWith("PK"u8))
        {
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            if (archive.Entries.Count > 2000 || archive.Entries.Sum(e => e.Length) > 100L * 1024 * 1024 ||
                archive.GetEntry("xl/workbook.xml") is null)
                throw new InvalidDataException("Unsupported workbook");
            stream.Position = 0;
        }
        try
        {
            using var reader = ExcelReaderFactory.CreateReader(stream);
            var sheets = new List<Sheet>();
            var total = 0;
            do
            {
                if (reader.FieldCount > 256) throw new InvalidDataException("Too many columns");
                var rows = new List<object?[]>();
                while (reader.Read())
                {
                    if (++total > MaxRows) throw new InvalidDataException("Too many rows");
                    var row = new object?[reader.FieldCount];
                    for (var i = 0; i < row.Length; i++) row[i] = reader.GetValue(i);
                    rows.Add(row);
                }
                sheets.Add(new(reader.Name ?? "", rows));
            } while (reader.NextResult() && sheets.Count < 20);
            return sheets;
        }
        catch (Exception ex) when (ex is not InvalidDataException)
        { throw new InvalidDataException("Unreadable workbook", ex); }
    }

    private static Sheet? Find(List<Sheet> sheets, string name) =>
        sheets.FirstOrDefault(s => Normalize(s.Name) == Normalize(name));

    private static string Text(object? value) => value switch
    {
        null => "",
        string s => s.Trim(),
        double d => d.ToString(CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture)?.Trim() ?? ""
    };

    private static string Normalize(string text) =>
        string.Join(' ', text.Replace('\u2013', '-').Replace('\u2014', '-').ToLowerInvariant()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static decimal Amount(object? value) => value switch
    {
        null or DBNull => 0m,
        double d => Round(Convert.ToDecimal(d)),
        decimal m => Round(m),
        int or long => Convert.ToDecimal(value),
        string s when s.Trim() is "" or "-" => 0m,
        string s when decimal.TryParse(s.Replace("\u00a0", "").Replace(" ", "").Replace(',', '.'), NumberStyles.Number,
            CultureInfo.InvariantCulture, out var n) => Round(n),
        _ => throw new InvalidDataException("Invalid amount")
    };

    private static int Count(object? value)
    {
        var n = Amount(value);
        return n >= 0m && n == decimal.Truncate(n) && n <= int.MaxValue ? (int)n : throw new InvalidDataException("Invalid count");
    }

    private static decimal Percent(string label) =>
        decimal.TryParse(label.Replace("%", "").Replace(',', '.').Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var p) && p is >= 0m and < 100m
            ? p : throw new InvalidDataException("Invalid VAT percent");

    private static DateTime ShiftStart(object? value)
    {
        if (value is DateTime date) return date;
        if (DateTime.TryParseExact(Text(value), ["yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd"],
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            return parsed;
        throw new InvalidDataException("Missing or invalid shift date");
    }

    private static decimal Round(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);
}
