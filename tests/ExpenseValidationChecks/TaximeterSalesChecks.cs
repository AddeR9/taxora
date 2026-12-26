using System.IO.Compression;
using System.Text;
using Taxora.Api.Accounting;
using Taxora.Domain.Accounting;

// Synthetic workbooks shaped like Cabman's "Intäktsrapport för körpass" and Åkarnet's (Halda) "Shifts" export.
internal static class TaximeterSalesChecks
{
    private static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception("Taximeter sales: " + name);
    }

    internal static void Run()
    {
        var month = new DateOnly(2026, 11, 1);
        object?[][] payments =
        [
            ["Typ", "Antal", "Bruttosumma", "Dricks", "Totalbelopp", "Andel"],
            ["Faktura - Uber", 76d, 13247d, null, 13247d, 0.9048d],
            ["Kontant", 6d, 2332d, null, 2332d, 0.0714d],
            ["PIN", 1d, 56d, null, 56d, 0.0119d],
            ["Swish", 1d, 413d, null, 413d, 0.0119d],
            ["Totalt", 84d, 16048d, 0d, 16048d, 1d]
        ];
        object?[][] vat =
        [
            ["Procent", "Bruttosumma", "Nettosumma", "Andel moms", "Antal"],
            ["6.00", 16048d, 15139.65d, 908.35d, 84d],
            ["Totalt", 16048d, 15139.65d, 908.35d, 84d]
        ];
        byte[] Cabman(object?[][] p) => Workbook(new() { ["Totalt_för_valda_förare"] = [["Namn", "Bruttobelopp"], ["Totalt", 16048d]],
            ["Betalningsöversikt"] = p, ["Översikt_körpass"] = [["Produktivitetstyp"]], ["Översikt_moms"] = vat, ["Fordonssummering"] = [["Fordon"]] });

        var cabman = TaximeterReports.ReadCabman(Cabman(payments), month);
        Check(TaximeterReports.Detect(Cabman(payments)) == TaxiIncomeProvider.Cabman, "Cabman export detected");
        Check(cabman is { Source: TaxiIncomeProvider.Cabman, Gross: 16048m, Net: 15139.65m, Vat: 908.35m, Trips: 84, Tips: 0m },
            "Cabman totals");
        decimal Channel(TaximeterSalesSummary s, TaximeterPaymentChannel c, TaxiIncomeProvider? p = null) =>
            s.Channels.SingleOrDefault(x => x.Channel == c && x.Platform == p)?.Gross ?? -1m;
        Check(Channel(cabman, TaximeterPaymentChannel.Platform, TaxiIncomeProvider.Uber) == 13247m &&
            Channel(cabman, TaximeterPaymentChannel.Cash) == 2332m && Channel(cabman, TaximeterPaymentChannel.Card) == 56m &&
            Channel(cabman, TaximeterPaymentChannel.Swish) == 413m, "Cabman payment channels");
        Check(TaximeterSalesPolicy.Assess(cabman).State == TaximeterSalesState.Ready, "Cabman month is ready");

        var online = payments.Select(r => r.ToArray()).ToArray();
        online[4] = ["Online betalning", 1d, 413d, null, 413d, 0.0119d];
        var review = TaximeterReports.ReadCabman(Cabman(online), month);
        Check(review.Unmapped is [{ Label: "Online betalning", Gross: 413m }] &&
            TaximeterSalesPolicy.Assess(review) is { State: TaximeterSalesState.NeedsReview } a && a.Issues.Contains("unmapped_payment_type"),
            "unknown payment type is kept for review, not guessed");
        var broken = payments.Select(r => r.ToArray()).ToArray();
        broken[5] = ["Totalt", 84d, 16000d, 0d, 16000d, 1d];
        Check(Throws(() => TaximeterReports.ReadCabman(Cabman(broken), month)), "payment totals must add up");

        Check(TaximeterReports.CabmanMonthFromFileName("Intäktsrapport för körpass_2026-11-01_2026-11-30.xlsx") == month &&
            TaximeterReports.CabmanMonthFromFileName("Intäktsrapport för körpass_2026-11-01_2026-11-15.xlsx") is null,
            "Cabman period only from a full calendar month");

        object?[] Header() => ["Shift", "CarRegisterNumber", "ShiftStartTime", "ShiftEndTime", "PaymentType", "Type", "Price",
            "VatPercent", "VatNetto", "VatAmount", "VatBrutto", "Waste", "Tips"];
        object?[] Trip(string shift, string start, string pay, string type, double gross, double net, double vat, double waste = 0, double tips = 0) =>
            [shift, "ABC123", start, start, pay, type, gross, 6d, net, vat, gross, waste, tips];
        byte[] Akarnet(params object?[][] rows) => Workbook(new() { ["ShiftSummary_fi"] = [Header(), .. rows] });
        var shifts = Akarnet(
            Trip("1", "2026-11-02 15:03:09", "Appbetalning", "bol", 181, 170.75, 10.25),
            Trip("1", "2026-11-02 15:03:09", "Appbetalning", "ube", 238, 224.53, 13.47),
            Trip("1", "2026-11-02 15:03:09", "Kontant", "", 106, 100, 6, tips: 20),
            Trip("1", "2026-11-02 15:03:09", "Bom", "-", 731, 689.62, 41.38, waste: 731),
            ["2", "ABC123", "2026-11-03 08:00:00", "2026-11-03 09:00:00", "", "", null, null, null, null, null, null, null],
            Trip("3", "2026-10-31 22:00:00", "Kontant", "", 500, 471.70, 28.30));
        Check(TaximeterReports.Detect(shifts) == TaxiIncomeProvider.Akarnet, "Åkarnet export detected");
        var akarnet = TaximeterReports.ReadAkarnet(shifts, month);
        Check(akarnet is { Gross: 525m, Vat: 29.72m, Net: 495.28m, Trips: 3, Tips: 20m, ExcludedNoShows: 1 },
            "Åkarnet sums trips of shifts started in the month, without no-shows or tips");
        Check(Channel(akarnet, TaximeterPaymentChannel.Platform, TaxiIncomeProvider.Bolt) == 181m &&
            Channel(akarnet, TaximeterPaymentChannel.Platform, TaxiIncomeProvider.Uber) == 238m &&
            Channel(akarnet, TaximeterPaymentChannel.Cash) == 106m, "Åkarnet channels from payment type and platform code");
        Check(TaximeterSalesPolicy.Assess(akarnet).State == TaximeterSalesState.Ready, "Åkarnet month is ready");
        var gift = TaximeterReports.ReadAkarnet(Akarnet(Trip("1", "2026-11-02 10:00:00", "Presentkort", "", 106, 100, 6),
            Trip("1", "2026-11-02 10:00:00", "Appbetalning", "xyz", 106, 100, 6)), month);
        Check(gift.Unmapped.Count == 2 && TaximeterSalesPolicy.Assess(gift).State == TaximeterSalesState.NeedsReview,
            "unknown payment type or platform code goes to review");
        Check(Throws(() => TaximeterReports.ReadAkarnet(Akarnet(Trip("1", "2026-11-02 10:00:00", "Kontant", "", 106, 100, 5)), month)),
            "trip VAT must add up");

        TaximeterSalesSummary Summary(TaximeterChannelSales channel) => new(TaxiIncomeProvider.Cabman, month, "t",
            [channel], [new(6m, 106m, 100m, 6m, 1)], [], 0m, 0);
        Check(TaximeterSalesPolicy.Assess(Summary(new(TaximeterPaymentChannel.Platform, TaxiIncomeProvider.Akarnet, 106m, 1))).State ==
            TaximeterSalesState.Invalid, "a platform channel must name a platform");
        Check(TaximeterSalesPolicy.Assess(Summary(new(TaximeterPaymentChannel.Cash, null, 100m, 1))).Issues.Contains("channels_do_not_match_vat_total"),
            "channels must match the VAT total");
        Check(TaximeterSalesPolicy.Assess(Summary(new(TaximeterPaymentChannel.Cash, null, 106m, 1)) with { Source = TaxiIncomeProvider.Uber })
            .Issues.Contains("source_not_taximeter"), "a platform is never a sales source");
        Check(TaximeterSalesPolicy.Assess(Summary(new(TaximeterPaymentChannel.Cash, null, 106m, 1)) with
            { VatRates = [new(12m, 106m, 94.64m, 11.36m, 1)] }).State == TaximeterSalesState.NeedsReview, "other VAT rates are reviewed");
        Console.WriteLine("Taximeter sales adapter checks passed.");
    }

    private static bool Throws(Action action)
    {
        try { action(); return false; }
        catch (InvalidDataException) { return true; }
    }

    // Minimal multi-sheet workbook with inline strings and numbers.
    private static byte[] Workbook(Dictionary<string, object?[][]> sheets)
    {
        static string Col(int i) => i < 26 ? ((char)('A' + i)).ToString() : Col(i / 26 - 1) + (char)('A' + i % 26);
        static string Esc(string s) => System.Security.SecurityElement.Escape(s)!;
        var parts = new Dictionary<string, string>();
        var names = sheets.Keys.ToArray();
        for (var s = 0; s < names.Length; s++)
        {
            var xml = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>");
            var rows = sheets[names[s]];
            for (var r = 0; r < rows.Length; r++)
            {
                xml.Append($"<row r=\"{r + 1}\">");
                for (var c = 0; c < rows[r].Length; c++)
                {
                    var cell = rows[r][c];
                    if (cell is null) continue;
                    xml.Append(cell is string text
                        ? $"<c r=\"{Col(c)}{r + 1}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{Esc(text)}</t></is></c>"
                        : $"<c r=\"{Col(c)}{r + 1}\"><v>{Convert.ToString(cell, System.Globalization.CultureInfo.InvariantCulture)}</v></c>");
                }
                xml.Append("</row>");
            }
            parts[$"xl/worksheets/sheet{s + 1}.xml"] = xml.Append("</sheetData></worksheet>").ToString();
        }
        parts["[Content_Types].xml"] = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
            string.Concat(names.Select((_, i) => $"<Override PartName=\"/xl/worksheets/sheet{i + 1}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>")) + "</Types>";
        parts["_rels/.rels"] = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>";
        parts["xl/workbook.xml"] = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets>" +
            string.Concat(names.Select((n, i) => $"<sheet name=\"{Esc(n)}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>")) + "</sheets></workbook>";
        parts["xl/_rels/workbook.xml.rels"] = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
            string.Concat(names.Select((_, i) => $"<Relationship Id=\"rId{i + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>")) + "</Relationships>";
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
            foreach (var (name, content) in parts)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write(content);
            }
        return stream.ToArray();
    }
}
