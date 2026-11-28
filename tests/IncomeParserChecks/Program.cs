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
Console.WriteLine("Income parser regression checks passed.");
