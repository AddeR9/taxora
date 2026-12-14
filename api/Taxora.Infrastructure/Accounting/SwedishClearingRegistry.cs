using System.Globalization;
using System.Text.RegularExpressions;

namespace Taxora.Api.Accounting;

// BSAB section 4, published 2026-11-26, retrieved 2026-12-14.
// https://www.bankinfrastruktur.se/framtidens-betalningsinfrastruktur/iban-och-svenskt-nationellt-kontonummer
// Adjacent ranges with identical institute names are consolidated. Nordea Plusgirot
// is normalized to Nordea for bank hints only. Retired 9300-9349 is excluded.
// This registry identifies an institute, not ownership or validity of an account.
public static class SwedishClearingRegistry
{
    public const string Version="2026-11-26";
    private static readonly (int Start,int End,string Bank)[] Ranges =
    {
        (1100,1199,"Nordea"),
        (1200,1399,"Danske Bank"),
        (1400,2099,"Nordea"),
        (2110,2119,"Juni Technology AB"),
        (2120,2129,"Steven AB"),
        (2130,2139,"Zimpler AB"),
        (2140,2149,"Trustly Group AB"),
        (2150,2159,"Revolut Bank UAB"),
        (2160,2169,"Trade Republic Bank"),
        (2170,2179,"PPRO Payment Services SA"),
        (2180,2189,"Stripe"),
        (2300,2399,"Ålandsbanken"),
        (2400,2499,"Danske Bank"),
        (3000,3399,"Nordea"),
        (3400,3409,"Länsförsäkringar Bank"),
        (3410,4999,"Nordea"),
        (5000,5999,"SEB"),
        (6000,6999,"Handelsbanken"),
        (7000,7999,"Swedbank"),
        (8000,8999,"Swedbank"),
        (9020,9029,"Länsförsäkringar Bank"),
        (9040,9049,"Citibank (filial)"),
        (9060,9069,"Länsförsäkringar Bank"),
        (9070,9079,"Multitude Bank plc."),
        (9100,9109,"Nordnet Bank"),
        (9120,9149,"SEB"),
        (9150,9169,"Skandiabanken"),
        (9170,9179,"Ikanobanken"),
        (9180,9189,"Danske Bank"),
        (9190,9199,"DNB Bank ASA, filial Sverige"),
        (9230,9239,"Marginalen Bank"),
        (9250,9259,"SBAB Bank"),
        (9270,9279,"ICA Banken"),
        (9280,9289,"Resurs Bank AB"),
        (9390,9399,"Landshypotek"),
        (9400,9449,"Forex Bank"),
        (9460,9469,"Santander Consumer Bank"),
        (9470,9479,"BNP Paribas"),
        (9500,9549,"Nordea"),
        (9550,9569,"Avanza Bank"),
        (9570,9579,"Sparbanken Syd"),
        (9580,9589,"Aion Bank"),
        (9590,9599,"EP Bank"),
        (9600,9609,"Banking Circle"),
        (9630,9639,"Lån & Spar Bank A/S, filial"),
        (9640,9649,"NOBA Bank Group"),
        (9650,9659,"MedMera Bank AB"),
        (9660,9669,"Svea Bank"),
        (9670,9679,"JAK Medlemsbank"),
        (9680,9689,"Enity Bank Group"),
        (9700,9709,"Ekobanken"),
        (9710,9719,"Lunar Bank"),
        (9750,9759,"Northmill AB"),
        (9780,9789,"Klarna Bank"),
        (9800,9809,"TF Bank Nordic AB"),
        (9960,9969,"Nordea"),
    };
    public static string[] Institutes()=>Ranges.Select(r=>r.Bank).Distinct(StringComparer.Ordinal).OrderBy(n=>n,StringComparer.Ordinal).ToArray();
    public static bool IsInstitute(string? bank)=>bank is not null && Ranges.Any(r=>r.Bank==bank);
    public static string? Find(string? clearing)
    {
        if(clearing is null)return null;
        var match=Regex.Match(clearing.Trim(),@"^([0-9]{4})(?:[- ]?([0-9]))?$");
        if(!match.Success)return null;
        var n=int.Parse(match.Groups[1].Value,CultureInfo.InvariantCulture);
        // Fifth digit is supported only for the Swedbank 8000 series.
        if(match.Groups[2].Success && (n<8000||n>8999))return null;
        foreach(var range in Ranges)
            if(n>=range.Start&&n<=range.End)return range.Bank;
        return null;
    }
    public static string? FromFileName(string fileName)
    {
        // Only explicit clearing labels or a recognized Personkonto export prefix.
        // Never scan arbitrary digits in filenames, dates or transaction descriptions.
        var m=Regex.Match(fileName,@"^(?:PERSONKONTO\s+|CLEARING(?:NUMMER)?\s*[:_ -]\s*)([0-9]{4}(?:-[0-9])?)(?=\s|_|-|\.|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        return m.Success?Find(m.Groups[1].Value):null;
    }
}
