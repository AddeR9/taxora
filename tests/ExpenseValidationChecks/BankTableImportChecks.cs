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
        var recipeBytes=Encoding.UTF8.GetBytes("sep=^\nKontonummer: 001234567890\nValuta: SEK\nDatum^Rubrik^Belopp\n2026/12/05^Synthetic secret^-100,00\n2026/12/04^Synthetic credit^200,00");
        var recipe=new BankDocumentReader.CsvRecipe("^",2);
        var recipeTable=BankDocumentReader.ReadRecipe(recipeBytes,recipe);
        Check(recipeTable is not null&&recipeTable.Rows.Length==2,"declarative reader with separator directive and metadata");
        Check(BankDocumentReader.Candidates(recipeBytes,".csv").Single().Signature==recipeTable!.Signature,"recipe replay uses the same structural signature");
        Check(BankDocumentReader.ReadRecipe(recipeBytes,new("^",3)) is null,"AI cannot skip first transaction");
        Check(BankDocumentReader.ReadRecipe(recipeBytes,new("^",0)) is null,"AI cannot bypass metadata");
        Check(BankDocumentReader.ReadRecipe(Encoding.UTF8.GetBytes("Valuta: EUR\nDatum^Rubrik^Belopp\n2026/12/05^Synthetic debit^-100,00"),new("^",1)) is null,"foreign currency metadata rejected");
        var probes=BankDocumentReader.ProbeCsv(recipeBytes,BankFormatAiProposer.MaskCell);
        var safeProbe=System.Text.Json.JsonSerializer.Serialize(probes);
        Check(!safeProbe.Contains("001234567890")&&!safeProbe.Contains("Synthetic secret")&&!safeProbe.Contains("2026/12/05")&&!safeProbe.Contains("100,00"),"raw structural probe excludes customer values");
        Check(probes.Single().HeaderRecord==2,"raw probe identifies bounded metadata prefix");
        var multiYear="Bokföringsdag;Belopp;Rubrik;Saldo;Valuta;\n2026/12/05;-100,00;Synthetic A;900,00;SEK;\n2025/01/02;200,00;Synthetic B;1000,00;SEK;\n2024/12/31;50,00;Synthetic C;800,00;SEK;";
        var multiYearTable=Read(multiYear).Table!;
        var multiYearMap=BankTableImport.Suggest(multiYearTable)!;
        var multiYearProjection=BankTableImport.Project(multiYearTable,multiYearMap,today);
        Check(multiYearProjection.Error is null&&multiYearProjection.Count==3&&multiYearProjection.Start==new DateOnly(2024,12,31)&&multiYearProjection.End==new DateOnly(2026,12,5),"multi-year statement uses actual dates and validates balance");
        var multiYearCanonical=BankCsvImport.Parse(multiYearProjection.Csv,multiYearProjection.Start!.Value,multiYearProjection.End!.Value,today);
        Check(multiYearCanonical.Error is null&&multiYearCanonical.Rows.Count==3,"canonical CSV retains every transaction across years");
        Check(BankCsvImport.Parse(multiYearProjection.Csv,multiYearProjection.Start.Value,new DateOnly(2026,12,1),today).Error=="invalid_date","canonical import still rejects transactions outside declared dates");
        Check(BankTableImport.Project(Read(multiYear.Replace("2026/12/05","2027/12/05")).Table!,multiYearMap,today).Error=="invalid_row","future dates remain rejected");
        Check(BankTableImport.Project(Read(multiYear.Replace("900,00","901,00")).Table!,multiYearMap,today).Error=="balance_mismatch","balance integrity remains enforced for multi-year statements");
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

        // Bank Excel export with title, holder, period and account lines above the table (synthetic values).
        object?[][] preamble=[
            ["Transaktioner Example",null,null,null,null,null,null,null,null,null],
            ["Example Holder",null,null,null,null,null,null,null,null,null],
            ["Skapad 2026-12-14 14:38 CET",null,null,"Alla insättningar och uttag",null,null,null,null,null,null],
            ["Valuta: SEK",null,null,"2026-11-01 till 2026-11-30",null,null,null,null,null,null],
            ["Clearingnummer: 81234",null,null,null,null,null,null,null,null,null],
            ["Kontonummer: 0012345678",null,null,null,null,null,null,null,null,null],
            [null,null,null,null,null,null,null,null,null,null],
            ["Radnummer","Bokföringsdag","Transaktionsdag","Valutadag","Referens","Beskrivning","Belopp","Bokfört saldo","",""],
            ["1","2026-11-02","2026-11-02","2026-11-02","","Synthetic fuel",-200.5,799.5,"",""],
            ["2","2026-11-04","2026-11-04","2026-11-04","REF1","Synthetic payout",1200,1999.5,"",""]];
        var excel=BankTableImport.Read(Xlsx(preamble),".xlsx").Table;
        Check(excel is { Layout:"excel:preamble", Headers.Length:8, Rows.Length:2 },"excel preamble is skipped");
        Check(excel!.Metadata?["clearing"]=="81234"&&excel.Metadata["account"]=="0012345678"&&excel.Metadata["currency"]=="SEK","text metadata kept");
        var excelMap=BankTableImport.Suggest(excel)!;
        Check(excelMap is { Date:1, Description:5, Amount:6, Balance:7, DecimalMark:"." },"export columns suggested");
        Check(BankTableImport.Project(excel,excelMap,today) is { Error:null, Count:2 },"excel export validates with balance");
        Check(BankTableImport.BankHint("Transaktioner_2026-12-14_14-38-43.xlsx",excel)=="Swedbank","clearing metadata identifies the institute");
        var excelKey=BankTableImport.VerifiedIdentityKey(excel,excelMap,org);
        Check(excelKey is not null&&excelKey!=BankTableImport.VerifiedIdentityKey(excel,excelMap,Guid.NewGuid()),"text account metadata binds per tenant");
        Check(excelKey!=BankTableImport.VerifiedIdentityKey(excel with {Metadata=new Dictionary<string,string>{["clearing"]="81234",["account"]="0012345679",["currency"]="SEK"}},excelMap,org),"full account number matters");
        Check(BankTableImport.VerifiedIdentityKey(excel with {Metadata=new Dictionary<string,string>{["account"]="0012345678",["currency"]="SEK"}},excelMap,org) is null,"no binding without clearing number");
        var eur=preamble.Select(r=>r.ToArray()).ToArray();eur[3][0]="Valuta: EUR";
        Check(BankTableImport.Read(Xlsx(eur),".xlsx").Table is null,"foreign currency preamble rejected");
        var noHeader=preamble.Take(7).ToArray();
        Check(BankTableImport.Read(Xlsx(noHeader),".xlsx").Table is null,"preamble without table is unreadable");
        Console.WriteLine("Bank table mapping, observed period and scoped identity checks passed.");
    }

    // Minimal workbook with inline strings and numbers; no styles or formulas.
    private static byte[] Xlsx(object?[][] rows)
    {
        static string Col(int i)=>((char)('A'+i)).ToString();
        static string Esc(string s)=>System.Security.SecurityElement.Escape(s)!;
        var width=rows.Max(r=>r.Length);
        var sheet=new StringBuilder($"<?xml version=\"1.0\" encoding=\"UTF-8\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><dimension ref=\"A1:{Col(width-1)}{rows.Length}\"/><sheetData>");
        for(var r=0;r<rows.Length;r++)
        {
            sheet.Append($"<row r=\"{r+1}\">");
            for(var c=0;c<rows[r].Length;c++)
            {
                var v=rows[r][c];
                if(v is null)continue;
                if(v is "")sheet.Append($"<c r=\"{Col(c)}{r+1}\"/>");
                else if(v is string s)sheet.Append($"<c r=\"{Col(c)}{r+1}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{Esc(s)}</t></is></c>");
                else sheet.Append($"<c r=\"{Col(c)}{r+1}\"><v>{Convert.ToString(v,System.Globalization.CultureInfo.InvariantCulture)}</v></c>");
            }
            sheet.Append("</row>");
        }
        sheet.Append("</sheetData></worksheet>");
        return Zip(new()
        {
            ["[Content_Types].xml"]="<?xml version=\"1.0\" encoding=\"UTF-8\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/></Types>",
            ["_rels/.rels"]="<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>",
            ["xl/workbook.xml"]="<?xml version=\"1.0\" encoding=\"UTF-8\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"Blad1\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>",
            ["xl/_rels/workbook.xml.rels"]="<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/></Relationships>",
            ["xl/worksheets/sheet1.xml"]=sheet.ToString()
        });
    }

    private static byte[] Zip(Dictionary<string,string> parts)
    {
        using var stream=new MemoryStream();
        using(var zip=new System.IO.Compression.ZipArchive(stream,System.IO.Compression.ZipArchiveMode.Create,true))
            foreach(var (name,content) in parts)
            {
                using var writer=new StreamWriter(zip.CreateEntry(name).Open(),new UTF8Encoding(false));
                writer.Write(content);
            }
        return stream.ToArray();
    }
}
