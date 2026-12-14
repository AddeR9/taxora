using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ExcelDataReader;
using Microsoft.VisualBasic.FileIO;

namespace Taxora.Api.Accounting;

// Deliberately narrow configurable table format. No source or account identity
// follows from matching a column structure. Never execute expressions/macros.
public sealed record BankTable(string Signature,string[] Headers,string[][] Rows,string Layout);
public sealed record BankTableMapping(int Date,int Description,int Amount,int? Balance,string DateFormat,string DecimalMark,
    int? Source=null,int? Account=null,int? Currency=null);
public sealed record BankTableRead(BankTable? Table,string? Error);
public sealed record BankLayoutOption(string Signature,string Layout,string[] Headers,int RowCount);
public sealed record BankRawInspection(string Encoding,string[] Lines,bool Truncated);
public sealed record BankTableProjection(string? Csv,DateOnly? Start,DateOnly? End,int Count,string? Error);
public static class BankTableImport
{
    private static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
    // Admin-only diagnostic. No raw content is sent to AI or shared knowledge.
    public static BankRawInspection? InspectRaw(byte[] bytes,string extension)
    {
        if(extension!=".csv"||bytes.Length is <1 or >1_000_000)return null;
        string text,encoding;
        try{(text,encoding)=DecodeCsv(bytes);}catch(DecoderFallbackException){return null;}
        using var reader=new StringReader(text);
        var lines=new List<string>();
        var truncated=false;
        while(reader.ReadLine() is { } line)
        {
            if(lines.Count==30){truncated=true;break;}
            if(line.Length>500){line=line[..500]+"…";truncated=true;}
            lines.Add(line);
        }
        return new(encoding,lines.ToArray(),truncated);
    }
    private static (string Text,string Encoding) DecodeCsv(byte[] bytes)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        if(bytes.AsSpan().StartsWith(new byte[]{0xff,0xfe}))
            return (new UnicodeEncoding(false,true,true).GetString(bytes,2,bytes.Length-2),"UTF-16 LE");
        if(bytes.AsSpan().StartsWith(new byte[]{0xfe,0xff}))
            return (new UnicodeEncoding(true,true,true).GetString(bytes,2,bytes.Length-2),"UTF-16 BE");
        try{return (new UTF8Encoding(false,true).GetString(bytes).TrimStart('\uFEFF'),"UTF-8");}
        catch(DecoderFallbackException){return (Encoding.GetEncoding(1252).GetString(bytes),"Windows-1252");}
    }
    public static BankTableRead Read(byte[] bytes,string extension)
    {
        if(bytes.Length is <1 or >2_000_000) return new(null,"file_size");
        try
        {
            if(extension==".csv")
            {
                if(bytes.Length>1_000_000)return new(null,"file_size");
                var (text,_)=DecodeCsv(bytes);
                if(text.Contains('\0'))return new(null,"invalid_table");
                var candidates=new List<BankTable>();
                foreach(var delimiter in new[]{";",",","\t"})
                {
                    try
                    {
                        using var reader=new TextFieldParser(new StringReader(text));
                        reader.SetDelimiters(delimiter);reader.HasFieldsEnclosedInQuotes=true;reader.TrimWhiteSpace=false;
                        var rows=new List<string[]>();
                        while(!reader.EndOfData)
                        {
                            var row=reader.ReadFields();
                            if(row is null || rows.Count>=5001 || row.Length>32)throw new FormatException();
                            rows.Add(row);
                        }
                        var result=MakeCsv(rows,"csv:"+delimiter);
                        if(result is not null)candidates.Add(result);
                    }
                    catch(Exception ex) when(ex is FormatException or MalformedLineException or ArgumentException){}
                }
                return candidates.Count==1?new(candidates[0],null):new(null,"unsupported_table");
            }
            if(extension is not (".xls" or ".xlsx"))return new(null,"unsupported_table");
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            using var stream=new MemoryStream(bytes,false);
            if(BankWorkbookImport.IsXlsx(bytes))
            {
                using(var archive=new ZipArchive(stream,ZipArchiveMode.Read,true))
                    if(archive.Entries.Count>200||archive.Entries.Sum(e=>e.Length)>32_000_000L)return new(null,"file_size");
                stream.Position=0;
            }
            else if(!bytes.AsSpan().StartsWith(new byte[]{0xd0,0xcf,0x11,0xe0,0xa1,0xb1,0x1a,0xe1}))return new(null,"invalid_table");
            using var excel=ExcelReaderFactory.CreateReader(stream);
            if(excel.ResultsCount!=1 || excel.FieldCount is <3 or >32)return new(null,"unsupported_table");
            var list=new List<string[]>();
            var physicalRows=0;
            while(excel.Read())
            {
                if(++physicalRows>5100||list.Count>=5001)return new(null,"row_limit");
                var row=new string[excel.FieldCount];
                for(int i=0;i<row.Length;i++)
                {
                    var value=excel.GetValue(i);
                    row[i]=value switch
                    {
                        null=>"",
                        string s=>s,
                        DateTime d when d.TimeOfDay==TimeSpan.Zero=>d.ToString("yyyy-MM-dd",Invariant),
                        double n when double.IsFinite(n)=>n.ToString("R",Invariant),
                        int n=>n.ToString(Invariant),
                        decimal n=>n.ToString(Invariant),
                        _=>throw new FormatException()
                    };
                }
                // Do not skip non-empty or malformed transaction rows.
                if(row.All(string.IsNullOrWhiteSpace))continue;
                list.Add(row);
            }
            var table=Make(list,"excel");
            return table is null?new(null,"unsupported_table"):new(table,null);
        }
        catch(Exception ex) when(ex is not OutOfMemoryException and not OperationCanceledException)
        {return new(null,"invalid_table");}
    }
    // Only explicitly labelled metadata may precede the header. Never search
    // arbitrarily for a header: that could silently discard transaction rows.
    // Enumerate only lossless interpretations: every nonblank record is
    // retained, except explicitly recognized metadata. No arbitrary row skipping.
    public static BankTable[] Candidates(byte[] bytes,string extension)
    {
        if(extension!=".csv"){var table=Read(bytes,extension).Table;return table is null?[]:[table];}
        if(bytes.Length is <1 or >1_000_000)return [];
        string text;try{(text,_)=DecodeCsv(bytes);}catch(DecoderFallbackException){return [];}
        if(text.Contains('\0'))return [];
        var candidates=new List<BankTable>();
        foreach(var delimiter in new[]{";",",","\t"})
        {
            try
            {
                using var reader=new TextFieldParser(new StringReader(text));
                reader.SetDelimiters(delimiter);reader.HasFieldsEnclosedInQuotes=true;reader.TrimWhiteSpace=false;
                var rows=new List<string[]>();
                while(!reader.EndOfData)
                {
                    var row=reader.ReadFields();
                    if(row is null||rows.Count>=5001||row.Length>32)throw new FormatException();
                    rows.Add(row);
                }
                var table=MakeCsv(rows,"csv:"+delimiter);
                if(table is not null)candidates.Add(table);
            }
            catch(Exception ex) when(ex is FormatException or MalformedLineException or ArgumentException){}
        }
        return candidates.ToArray();
    }
    public static BankTable? Select(byte[] bytes,string extension,string? signature)
        => signature is null?Read(bytes,extension).Table:Candidates(bytes,extension).SingleOrDefault(t=>t.Signature==signature);
    public static bool IsCsvText(byte[] bytes)
    {
        try{return !DecodeCsv(bytes).Text.Contains('\0');}catch(DecoderFallbackException){return false;}
    }
    private static BankTable? MakeCsv(List<string[]> rows,string layout)
    {
        var index=0;
        while(index<rows.Count && index<12 && IsMetadata(rows[index]))
        {
            var label=rows[index][0].Trim().TrimEnd(':').ToLowerInvariant();
            if(label is ("valuta" or "currency") && rows[index][1].Trim()!="SEK")return null;
            index++;
        }
        if(index==0)return Make(rows,layout);
        if(index==rows.Count)return null;
        return Make(rows.Skip(index).ToList(),layout+":metadata");
    }

    private static bool IsMetadata(string[] row)
    {
        if(row.Length==0)return false;
        var label=row[0].Trim().TrimEnd(':').ToLowerInvariant();
        return label is ("konto" or "kontonummer" or "personkonto" or "bank" or "valuta" or "clearingnummer" or "account" or "account number" or "currency")
            && row.Length>=2 && !string.IsNullOrWhiteSpace(row[1])
            && row.Skip(2).All(string.IsNullOrWhiteSpace)
            && row[1].Length<=100 && !row[1].Any(char.IsControl);
    }

    // Display-only clues; neither filename nor bank name is proof of ownership.
    public static string? BankHint(string fileName,BankTable? table)
    {
        var known=new[]{"Nordea","Swedbank","Skandia","SEB","Handelsbanken","Danske Bank","Länsförsäkringar"};
        var hints=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var clearingBank=SwedishClearingRegistry.FromFileName(fileName);
        if(clearingBank is not null)hints.Add(clearingBank);
        foreach(var bank in known)
            if(Regex.IsMatch(fileName,@"(?<![\p{L}\p{N}])"+Regex.Escape(bank)+@"(?![\p{L}\p{N}])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))
                hints.Add(bank);
        if(Regex.IsMatch(fileName,@"^personkonto(?:\s|_|-)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))
            hints.Add("Nordea");
        if(table is not null)
        {
            var source=Array.FindIndex(table.Headers,h=>h is "bank" or "banknamn" or "bank name");
            if(source>=0)
            {
                var values=table.Rows.Select(r=>r[source].Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                if(values.Length!=1)return null;
                var bank=known.FirstOrDefault(b=>string.Equals(b,values[0],StringComparison.OrdinalIgnoreCase));
                if(bank is null)return null;
                hints.Add(bank);
            }
            var clearing=Array.FindIndex(table.Headers,h=>h is "clearingnummer" or "clearing number" or "clearing");
            if(clearing>=0)
            {
                var values=table.Rows.Select(r=>r[clearing].Trim()).Distinct(StringComparer.Ordinal).ToArray();
                if(values.Length!=1)return null;
                var institute=SwedishClearingRegistry.Find(values[0]);
                if(institute is null)return null;
                hints.Add(institute);
            }
        }
        return hints.Count==1?hints.Single():null;
    }

    private static BankTable? Make(List<string[]> rows,string layout)
    {
        if(rows.Count<2)return null;
        var headers=rows[0].Select(s=>s.Trim().Normalize(NormalizationForm.FormKC).ToLowerInvariant()).ToArray();
        if(headers.Length is <3 or >32 || headers.Any(h=>h.Length is <1 or >80||h.Any(char.IsControl)) ||
            headers.Distinct(StringComparer.Ordinal).Count()!=headers.Length ||
            rows.Skip(1).Any(row=>row.Length!=headers.Length||row.Any(s=>s.Length>1000||s.Any(char.IsControl))))return null;
        // Only the structural digest is shared. No header text/values in registry.
        var sig=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new[]{layout}.Concat(headers).ToArray()))));
        return new(sig,headers,rows.Skip(1).ToArray(),layout);
    }
    public static BankTableMapping? Suggest(BankTable table)
    {
        int Find(params string[] labels)
        {
            var matches=table.Headers.Select((h,i)=>(h,i)).Where(x=>labels.Contains(x.h,StringComparer.Ordinal)).ToArray();
            return matches.Length==1?matches[0].i:-1;
        }
        var date=Find("date","bokföringsdag","bokföringsdatum","booking date");
        var description=Find("description","text","beskrivning","transaktionstext");
        var amount=Find("amount","belopp");
        var balance=Find("saldo","balance");
        if(date<0||description<0||amount<0)return null;
        var source=Find("bank","banknamn","bank name");
        var account=Find("kontonummer","account number","account");
        var currency=Find("valuta","currency");
        var m=new BankTableMapping(date,description,amount,balance<0?null:balance,"yyyy-MM-dd",
            table.Rows.Any(row=>row[amount].Contains(','))?",":".",source<0?null:source,account<0?null:account,currency<0?null:currency);
        return m;
    }
    // Only explicit, constant CSV source/account/currency columns can participate
    // in automatic account binding. No filename, suffix, row amounts, or inferred
    // provider. Excel numeric cells may lose account leading zeroes, so not used.
    public static string? VerifiedIdentityKey(BankTable table,BankTableMapping mapping,Guid org)
    {
        if(org==Guid.Empty||!table.Layout.StartsWith("csv:",StringComparison.Ordinal)||
           mapping.Source is not int source||mapping.Account is not int account||mapping.Currency is not int currency||
           new[]{source,account,currency}.Distinct().Count()!=3||
           new[]{source,account,currency}.Any(i=>i<0||i>=table.Headers.Length)||table.Rows.Length==0)return null;
        var bank=table.Rows[0][source].Trim().Normalize(NormalizationForm.FormKC).ToLowerInvariant();
        var reference=BankWorkbookImport.NormalizeAccount(table.Rows[0][account]);
        if(bank.Length is <2 or >80||!Regex.IsMatch(bank,@"^[\p{L}][\p{L} .&-]+$")||reference is null)return null;
        if(table.Rows.Any(r=>r[source].Trim().Normalize(NormalizationForm.FormKC).ToLowerInvariant()!=bank||
            BankWorkbookImport.NormalizeAccount(r[account])!=reference||r[currency].Trim()!="SEK"))return null;
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("bank-intake-binding-v1|"+org.ToString("N")+"|"+table.Signature+"|"+bank+"|"+reference)));
    }
    public static BankTableProjection Project(BankTable table,BankTableMapping? mapping,DateOnly today)
    {
        static BankTableProjection Fail(string code)=>new(null,null,null,0,code);
        if(mapping is null || mapping.DateFormat is not ("yyyy-MM-dd" or "yyyyMMdd" or "dd.MM.yyyy" or "dd/MM/yyyy") ||
            mapping.DecimalMark is not ("." or ","))return Fail("invalid_mapping");
        var columns=new[]{mapping.Date,mapping.Description,mapping.Amount}.Concat(
            new[]{mapping.Balance,mapping.Source,mapping.Account,mapping.Currency}.Where(x=>x.HasValue).Select(x=>x!.Value)).ToArray();
        if(columns.Any(i=>i<0||i>=table.Headers.Length)||columns.Distinct().Count()!=columns.Length)return Fail("invalid_mapping");
        if(mapping.Currency is int currencyColumn && table.Rows.Any(row=>!string.Equals(row[currencyColumn].Trim(),"SEK",StringComparison.Ordinal)))
            return Fail("currency_mismatch");
        var culture=(CultureInfo)Invariant.Clone();
        culture.NumberFormat.NumberDecimalSeparator=mapping.DecimalMark;
        bool Money(string s,out decimal value)=>decimal.TryParse(s.Trim(),NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,culture,out value)
            && value>=-9999999999.99m && value<=9999999999.99m && decimal.Round(value,2)==value;
        var rows=new List<(DateOnly Date,string Description,decimal Amount,decimal? Balance)>();
        foreach(var row in table.Rows)
        {
            if(!DateOnly.TryParseExact(row[mapping.Date].Trim(),mapping.DateFormat,Invariant,DateTimeStyles.None,out var date)||
                date.Year<2000||date>today||!Money(row[mapping.Amount],out var amount)||amount==0||
                string.IsNullOrWhiteSpace(row[mapping.Description])||row[mapping.Description].Length>500)return Fail("invalid_row");
            decimal? balance=null;
            if(mapping.Balance is int bi)
            {
                if(!Money(row[bi],out var v))return Fail("invalid_balance");
                balance=v;
            }
            rows.Add((date,row[mapping.Description],amount,balance));
        }
        if(rows.Count==0)return Fail("empty_table");
        var start=rows.Min(x=>x.Date);var end=rows.Max(x=>x.Date);
        if(end.DayNumber-start.DayNumber>365)return Fail("period_limit");
        if(mapping.Balance is not null)
        {
            var asc=true;var desc=true;
            for(var i=1;i<rows.Count;i++)
            {
                var a=rows[i-1];var b=rows[i];
                asc &= a.Date<=b.Date && a.Balance+b.Amount==b.Balance;
                desc &= a.Date>=b.Date && b.Balance+a.Amount==a.Balance;
            }
            if(!asc&&!desc)return Fail("balance_mismatch");
        }
        var csv=new StringBuilder("date;description;amount\n");
        foreach(var row in rows)
            csv.Append(row.Date.ToString("yyyy-MM-dd",Invariant)).Append(';').Append('"')
                .Append(row.Description.Replace("\"","\"\"")).Append('"').Append(';')
                .Append(row.Amount.ToString("0.00",Invariant)).Append('\n');
        var canonical=BankCsvImport.Parse(csv.ToString(),start,end,today);
        if(canonical.Error is not null||canonical.Rows.Count!=rows.Count)return Fail(canonical.Error??"row_count");
        return new(csv.ToString(),start,end,rows.Count,null);
    }
}
