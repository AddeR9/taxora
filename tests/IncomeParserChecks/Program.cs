using Taxora.Api.Accounting;

static void Check(bool condition, string name)
{
    if (!condition) throw new Exception("Failed: " + name);
}
const string uber = """
Skattesammanfattning för perioden 2024/7
Diverse 460,00 kr
Brutto: inkört belopp (inklusive Ubers serviceavgift) 1 21 400,00 kr
Rekommendationsersättning / Förarincitament 420,00 kr
Totalbelopp 21 400,00 kr
Totalbelopp 880,00 kr
Moms på transport 1 147,03 kr
Moms på Uber-serviceavgift 0,00 kr
Serviceavgift för Uber-resor 5 125,59 kr
Kilometer på resa 1529 km
""";
const string bolt = """
Månadssammanfattning för perioden
01.02.2024 - 29.02.2024
Resekostnad (kontant) 0,00 kr Bonusar 0,00 kr
Resekostnad (appbetalning) 3 051,00 kr Andra ersättningar 0,00 kr
Avbokningsavgift 0,00 kr TOTALT 0,00 kr
Vägtullsavgift 0,00 kr
Bokningsavgift 0,00 kr
Dricks 140,00 kr
TOTALT 3 191,00 kr
AVDRAG MOMSUPPDELNING
Bolts avgift efter avdrag 701,73 kr TOTALT 172,68 kr
Andra avgifter 0,00 kr
TOTALT 701,73 kr
Antal slutförda resor 13
Körsträcka under resa 224.13 km
""";
var u = new UberMonthlySummaryParser();
var b = new BoltMonthlySummaryParser();
var a = u.Parse(uber);
Check(a is { GrossFare: 21400m, PlatformFee: 5125.59m, ReportedVat: 1147.03m, OtherIncome: 460m, Incentives: 420m, Tips: null, TripCount: null }, "Uber amounts");
Check(a?.PeriodStart == new DateOnly(2024,7,1) && a?.PeriodEnd == new DateOnly(2024,7,31), "Uber period");
var z = b.Parse(bolt);
Console.WriteLine("Bolt fixture parsed: " + System.Text.Json.JsonSerializer.Serialize(z));
Check(z != null, "Bolt statement recognized");
Check(z?.GrossFare == 3051m, "Bolt gross fare");
Check(z?.Tips == 140m, "Bolt tips");
Check(z?.PlatformFee == 701.73m, "Bolt platform fee");
Check(z?.ReportedVat == 172.68m, "Bolt VAT");
Check(z?.ReportedFareTotal == 3191m, "Bolt fare total");
Check(z?.TripCount == 13, "Bolt trip count");
Check(z?.DistanceKm == 224.13m, "Bolt distance");
Check(z?.PeriodEnd == new DateOnly(2024,2,29), "Leap month");
Check(b.Parse(bolt.Replace("29.02.2024", "28.02.2024")) is null, "Incomplete period");
Check(b.Parse(bolt.Replace("3 191,00", "3 190,00")) is null, "Bolt total mismatch");
Check(u.Parse(uber.Replace("880,00", "881,00")) is null, "Uber total mismatch");
Check(u.Parse(bolt) is null && b.Parse(uber) is null, "Wrong provider");
Check(u.Parse("Kvitto") is null && b.Parse("Kvitto") is null, "Unrelated document");
// Generate a PDF in memory with separate, positioned text fragments. No customer files in Git.
static byte[] MakePdf(string text)
{
    var encoding = System.Text.Encoding.Latin1;
    var stream = new System.Text.StringBuilder("BT /F1 9 Tf 12 TL 30 780 Td\n");
    foreach (var line in text.Split('\n'))
    {
        stream.Append("(").Append(line.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)")).Append(") Tj T*\n");
    }
    stream.Append("ET\n");
    var content = stream.ToString();
    var objects = new[] {
        "<< /Type /Catalog /Pages 2 0 R >>",
        "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
        "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 842 842] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>",
        "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
        "<< /Length " + encoding.GetByteCount(content) + " >>\nstream\n" + content + "endstream"
    };
    var pdf = new System.Text.StringBuilder("%PDF-1.4\n");
    var offsets = new List<int>();
    for (var i = 0; i < objects.Length; i++)
    {
        offsets.Add(encoding.GetByteCount(pdf.ToString()));
        pdf.Append(i + 1).Append(" 0 obj\n").Append(objects[i]).Append("\nendobj\n");
    }
    var xref = encoding.GetByteCount(pdf.ToString());
    pdf.Append("xref\n0 6\n0000000000 65535 f \n");
    foreach (var offset in offsets) pdf.Append(offset.ToString("D10", System.Globalization.CultureInfo.InvariantCulture)).Append(" 00000 n \n");
    pdf.Append("trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n").Append(xref).Append("\n%%EOF\n");
    return encoding.GetBytes(pdf.ToString());
}
Check(typeof(IncomePdfReader).Assembly.GetName().Name == "Taxora.Infrastructure" &&
    typeof(UberMonthlySummaryParser).Assembly == typeof(IncomePdfReader).Assembly,
    "PDF and income parsers are production infrastructure adapters");
var uberPdf = MakePdf(uber);
var boltPdf = MakePdf(bolt);
Check(IncomePdfReader.ReadPoppler(uberPdf).Statement == a, "Uber PDF Poppler extraction");
Check(IncomePdfReader.ReadPoppler(boltPdf).Statement == z, "Bolt PDF Poppler extraction");
Check(IncomePdfReader.Read(uberPdf).Statement == a, "Uber PDF pipeline");
Check(IncomePdfReader.Read(boltPdf).Statement == z, "Bolt PDF pipeline");
TaxiIncomeReportChecks.Run(a!, z!);
var origin=new Taxora.Domain.Accounting.TaxiIncomeReportOrigin(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid());
var jsonOptions=new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
var cached=System.Text.Json.JsonSerializer.Serialize(a,jsonOptions);
var hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(uberPdf));
PlatformReportVerificationResult Verify(byte[] bytes,string checksum,string json,DateOnly period)=>
    PlatformTaxiReportVerifier.Verify(origin,Taxora.Domain.Accounting.TaxiIncomeProvider.Uber,period,
        bytes,uberPdf.LongLength,checksum,json);
Check(Verify(uberPdf,hash,cached,a!.PeriodStart) is {State:PlatformReportVerificationState.VerifiedReportOnly,Report:not null},
    "stored original PDF verified as report only");
var altered=uberPdf.ToArray();altered[^1]^=1;
Check(Verify(altered,hash,cached,a.PeriodStart).State==PlatformReportVerificationState.IntegrityMismatch,
    "changed original rejected");
Check(Verify(uberPdf,hash,System.Text.Json.JsonSerializer.Serialize(a with {GrossFare=a.GrossFare+1m},jsonOptions),a.PeriodStart)
    .State==PlatformReportVerificationState.ParseMismatch,"cached extraction cannot replace original");
Check(Verify(uberPdf,hash,cached,a.PeriodStart.AddMonths(1)).State==PlatformReportVerificationState.UnsupportedReport,
    "wrong report period rejected");
Check(Verify(uberPdf,hash,"{}",a.PeriodStart).State==PlatformReportVerificationState.ParseMismatch,"missing fields rejected");
var boltHash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(boltPdf));
Check(PlatformTaxiReportVerifier.Verify(origin,Taxora.Domain.Accounting.TaxiIncomeProvider.Bolt,z!.PeriodStart,
    boltPdf,boltPdf.LongLength,boltHash,System.Text.Json.JsonSerializer.Serialize(z,jsonOptions)).State==
    PlatformReportVerificationState.VerifiedReportOnly,"Bolt original independently reparsed");
Console.WriteLine("Income parser and PDF regression checks passed.");
