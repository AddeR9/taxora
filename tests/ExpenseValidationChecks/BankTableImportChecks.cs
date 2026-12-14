using System.Text;
using Taxora.Api.Accounting;
internal static class BankTableImportChecks
{
    public static void Run()
    {
        void Check(bool ok,string name){if(!ok)throw new Exception("Failed: "+name);}
        var today=new DateOnly(2026,12,14);
        var data="Bokföringsdag;Text;Belopp;Saldo\n2026-11-02;Glimra;-200,00;800,00\n2026-11-04;Uber;1200,00;2000,00";
        BankTableRead Read(string csv)=>BankTableImport.Read(Encoding.UTF8.GetBytes(csv),".csv");
        var utf16=Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(data)).ToArray();
        Check(BankTableImport.Read(utf16,".csv").Table?.Rows.Length==2,"UTF16 BOM CSV");
        var raw=BankTableImport.InspectRaw(Encoding.UTF8.GetBytes("unsupported\n"+data),".csv");
        Check(raw is not null&&raw.Lines[0]=="unsupported"&&raw.Lines.Length==4,"inspect unsupported original");
        var longRaw=BankTableImport.InspectRaw(Encoding.UTF8.GetBytes(string.Join("\n",Enumerable.Repeat(new string('x',600),40))),".csv");
        Check(longRaw is {Truncated:true}&&longRaw.Lines.Length==30&&longRaw.Lines[0].Length==501,"bounded raw preview");
        var candidates=BankTableImport.Candidates(Encoding.UTF8.GetBytes(data),".csv");
        Check(candidates.Length==1&&BankTableImport.Select(Encoding.UTF8.GetBytes(data),".csv",candidates[0].Signature)?.Signature==candidates[0].Signature,"explicit structural selection");
        Check(BankTableImport.Select(Encoding.UTF8.GetBytes(data),".csv","invalid") is null,"reject unknown candidate");
        var alternative=Read("Datum;Rubrik;Belopp\n02-11-2026;Taxi;-20,00").Table!;
        Check(BankTableImport.Project(alternative,BankTableImport.Suggest(alternative),today).Count==1,"additional date and header aliases");
        Check(BankTableImport.Candidates(Encoding.UTF8.GetBytes("unknown;metadata\n"+data),".csv").Length==0,"no arbitrary row discard");
        var export="Bokföringsdag;Belopp;Avsändare;Mottagare;Namn;Rubrik;Saldo;Valuta;\n2026/12/05;-100,00;example;;;Synthetic debit;900,00;SEK;\n2026/12/04;200,00;;example;;Synthetic credit;1000,00;SEK;";
        var exportTable=Read(export).Table!;
        Check(exportTable.Headers.Length==8&&exportTable.Rows.Length==2,"generic empty-tail normalization");
        var exportMap=BankTableImport.Suggest(exportTable);
        Check(exportMap is {DateFormat:"yyyy/MM/dd",Date:0,Amount:1,Description:5,Balance:6,Currency:7},"observed format suggestion");
        Check(BankTableImport.Project(exportTable,exportMap,today).Count==2,"synthetic export validates all rows");
        Check(Read(export+"unexpected").Table is null,"nonempty anonymous trailing field not discarded");
        Check(Read(export+"\n2026/12/03;-20;example;;;Test;800;SEK").Table is null,"inconsistent width rejected");
        var shapes=BankInterpretationProfile.Describe(exportTable,h=>h=="bokföringsdag"?h:"[other]");
        Check(shapes[0].DateFormats.Contains("yyyy/MM/dd")&&shapes[1].DecimalMarks.Contains(",")&&shapes[1].HasNegativeValues,"shape evidence without raw values");
        var serialized=System.Text.Json.JsonSerializer.Serialize(shapes);
        Check(!serialized.Contains("Synthetic")&&!serialized.Contains("2026/12/05")&&!serialized.Contains("900,00")&&!serialized.Contains("example"),"profile contains no original cell values");
        Check(Read(data.Replace(';','|')).Table is not null,"generic pipe delimiter");
        var table=Read(data).Table!;
        var map=BankTableImport.Suggest(table)!;
        var parsed=BankTableImport.Project(table,map,today);
        Check(parsed.Error is null&&parsed.Start==new DateOnly(2026,11,2)&&parsed.End==new DateOnly(2026,11,4)&&parsed.Count==2,"derive observed span");
        Check(Read(data.Replace("Glimra","Circle K").Replace("Uber","Bolt")).Table?.Signature==table.Signature,"structural identity not merchant");
        Check(Read(data.Replace("Text","Description")).Table?.Signature!=table.Signature,"changed headers new structure");
        Check(BankTableImport.Project(Read(data.Replace("2000,00","2001,00")).Table!,map,today).Error=="balance_mismatch","balance conflict fails whole file");
        Check(BankTableImport.Project(Read(data.Replace("-200,00","-200,001")).Table!,map,today).Error=="invalid_row","no silent rounding");
        Check(Read(data+"\nbad;row").Table is null,"no discarded malformed row");
        Check(BankTableImport.Project(table,map with {Amount=map.Date},today).Error=="invalid_mapping","duplicate column blocked");
        Check(BankTableImport.Project(table,map with {DecimalMark="."},today).Error=="invalid_row","explicit numeric culture");
        Check(Read("Date;Text;Amount\n2026-11-02;\"Taxi; fee\";-2").Table?.Rows[0][1]=="Taxi; fee","quoted delimiter preserved");
        var metadata=Read("Personkonto;001234567890\nValuta;SEK\n"+data).Table;
        Check(metadata is not null&&metadata.Rows.Length==2,"labelled metadata before header");
        Check(metadata is not null&&BankTableImport.Project(metadata,map,today).Error is null,"metadata table projects");
        Check(Read("Valuta;EUR\n"+data).Table is null,"non-SEK metadata rejected");
        Check(Read("unrecognized;metadata\n"+data).Table is null,"unknown preamble not discarded");
        Check(BankTableImport.BankHint("PERSONKONTO example.csv",table)=="Nordea","filename hint only");
        Check(BankTableImport.BankHint("PERSONKONTO Swedbank.csv",table) is null,"conflicting hints remain unknown");
        Check(BankTableImport.BankHint("statement.csv",table) is null,"structure alone not a bank hint");
        Check(SwedishClearingRegistry.Find("3307")=="Nordea","Nordea clearing");
        Check(SwedishClearingRegistry.Find("8000-1")=="Swedbank","five digit clearing");
        Check(SwedishClearingRegistry.Find("89999")=="Swedbank","five digit upper boundary");
        Check(SwedishClearingRegistry.Find("33071") is null,"five digits not valid for Nordea");
        Check(SwedishClearingRegistry.Find("3400")=="Länsförsäkringar Bank","range boundary");
        Check(SwedishClearingRegistry.Find("3409")=="Länsförsäkringar Bank","range end");
        Check(SwedishClearingRegistry.Find("3410")=="Nordea","next range");
        Check(SwedishClearingRegistry.Find("9300") is null,"retired series");
        Check(SwedishClearingRegistry.Find("2150")=="Revolut Bank UAB","current institution");
        Check(SwedishClearingRegistry.Find("9809")=="TF Bank Nordic AB","current new series");
        Check(SwedishClearingRegistry.FromFileName("PERSONKONTO 3307 00 12345.csv")=="Nordea","structured file name");
        Check(SwedishClearingRegistry.FromFileName("report 3307.csv") is null,"arbitrary digits not evidence");
        Check(BankTableImport.BankHint("PERSONKONTO 5000 00 12345.csv",table) is null,"conflicting clearing and filename");
        var accountCsv="Date;Text;Amount;Bank;Kontonummer;Valuta\n2026-11-02;Taxi;-20;Example Bank;001234567890;SEK\n2026-11-03;Taxi;30;Example Bank;001234567890;SEK";
        var withIdentity=Read(accountCsv).Table!;var im=BankTableImport.Suggest(withIdentity)!;var org=Guid.NewGuid();
        var key=BankTableImport.VerifiedIdentityKey(withIdentity,im,org);
        Check(key is not null&&key!=BankTableImport.VerifiedIdentityKey(withIdentity,im,Guid.NewGuid()),"account binding is tenant scoped");
        Check(key!=BankTableImport.VerifiedIdentityKey(Read(accountCsv.Replace("001234567890","001234567891")).Table!,im,org),"full account identity matters");
        Check(BankTableImport.VerifiedIdentityKey(Read(accountCsv.Replace("SEK","EUR")).Table!,im,org) is null,"foreign currency cannot bind");
        Check(BankTableImport.Project(Read(accountCsv.Replace("SEK","EUR")).Table!,im,today).Error=="currency_mismatch","foreign currency cannot import");
        Check(BankTableImport.VerifiedIdentityKey(table,map,org) is null,"format alone does not establish account");
        Console.WriteLine("Bank table mapping, observed period and scoped identity checks passed.");
    }
}
