using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ExcelDataReader;
using Microsoft.VisualBasic.FileIO;

namespace Taxora.Api.Accounting;

// Transport layer: lossless table candidates, no bank-specific interpretation.
public static class BankDocumentReader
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
                var candidates=Candidates(bytes,extension);
                return candidates.Length==1?new(candidates[0],null):new(null,"unsupported_table");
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
            var (header,metadata)=ExcelPreamble(list);
            if(header<0)return new(null,"unsupported_table");
            var table=Make(list.Skip(header).ToList(),header>0?"excel:preamble":"excel",metadata);
            return table is null?new(null,"unsupported_table"):new(table,null);
        }
        catch(Exception ex) when(ex is not OutOfMemoryException and not OperationCanceledException)
        {return new(null,"invalid_table");}
    }
    // Bounded declarative CSV recipe: no code execution or arbitrary row deletion.
    public sealed record CsvRecipe(string Delimiter,int HeaderRecord);
    public sealed record CsvProbe(string Delimiter,int HeaderRecord,string[][] Records);
    private static readonly string[] Delimiters=[";",",","\t","|","^","~"];
    private sealed record CsvRecords(string Delimiter,List<string[]> Rows,bool Directive);
    private static CsvRecords[] ReadCsvRecords(byte[] bytes)
    {
        if(bytes.Length is <1 or >1_000_000)return [];
        string text;try{(text,_)=DecodeCsv(bytes);}catch(DecoderFallbackException){return [];}
        if(text.Contains('\0'))return [];
        // Excel-style separator directive is a transport instruction, not a row.
        string? declared=null;
        using(var lines=new StringReader(text))
        {
            var first=lines.ReadLine();
            if(first is {Length:5}&&first.StartsWith("sep=",StringComparison.OrdinalIgnoreCase)&&Delimiters.Contains(first[4..]))
            {
                declared=first[4..];
                text=lines.ReadToEnd();
            }
        }
        var result=new List<CsvRecords>();
        foreach(var delimiter in declared is null?Delimiters:new[]{declared})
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
                result.Add(new(delimiter,rows,declared is not null));
            }
            catch(Exception ex) when(ex is FormatException or MalformedLineException or ArgumentException){}
        }
        return result.ToArray();
    }
    // Probe before requiring a rectangular table. The caller must mask all cells.
    public static CsvProbe[] ProbeCsv(byte[] bytes,Func<string,string> mask)
        =>ReadCsvRecords(bytes).Select(r=>new CsvProbe(r.Delimiter,HeaderRecord(r.Rows),
            r.Rows.Take(16).Select(row=>row.Select(mask).ToArray()).ToArray())).ToArray();

    public static BankTable[] Candidates(byte[] bytes,string extension)
    {
        if(extension!=".csv"){var table=Read(bytes,extension).Table;return table is null?[]:[table];}
        return ReadCsvRecords(bytes).Select(r=>ApplyRecipe(r,new(r.Delimiter,HeaderRecord(r.Rows))))
            .OfType<BankTable>().ToArray();
    }
    public static BankTable? ReadRecipe(byte[] bytes,CsvRecipe recipe)
    {
        if(!Delimiters.Contains(recipe.Delimiter)||recipe.HeaderRecord is <0 or >12)return null;
        var records=ReadCsvRecords(bytes).SingleOrDefault(r=>r.Delimiter==recipe.Delimiter);
        return records is null?null:ApplyRecipe(records,recipe);
    }
    private static BankTable? ApplyRecipe(CsvRecords records,CsvRecipe recipe)
    {
        var index=HeaderRecord(records.Rows);
        // Only a prefix of recognized metadata may be omitted. An AI-selected
        // later record can never silently discard a transaction.
        if(recipe.HeaderRecord!=index||index<0||index>=records.Rows.Count)return null;
        var layout="csv:"+records.Delimiter+(records.Directive?":directive":"")+(index>0?":metadata":"");
        var metadata=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var row in records.Rows.Take(index))
            if(TryMetadata(row,out var label,out var value)&&MetadataKey(label) is { } key)
            {
                if(metadata.TryGetValue(key,out var seen)&&seen!=value)return null;
                metadata[key]=value;
            }
        return Make(records.Rows.Skip(index).ToList(),layout,metadata.Count==0?null:metadata);
    }
    public static BankTable? Select(byte[] bytes,string extension,string? signature)
        => signature is null?Read(bytes,extension).Table:Candidates(bytes,extension).SingleOrDefault(t=>t.Signature==signature);
    public static bool IsCsvText(byte[] bytes)
    {
        try{return !DecodeCsv(bytes).Text.Contains('\0');}catch(DecoderFallbackException){return false;}
    }
    private static int HeaderRecord(List<string[]> rows)
    {
        var index=0;
        while(index<rows.Count&&index<12&&TryMetadata(rows[index],out var label,out var value))
        {
            if(label is ("valuta" or "currency")&&value!="SEK")return -1;
            index++;
        }
        return index;
    }
    private static bool TryMetadata(string[] row,out string label,out string value)
    {
        label="";value="";
        if(row.Length==0)return false;
        // Generic key:value or key;value metadata, never arbitrary preamble text.
        if(row.Skip(1).All(string.IsNullOrWhiteSpace))
        {
            var colon=row[0].IndexOf(':');
            if(colon<=0)return false;
            label=row[0][..colon].Trim().ToLowerInvariant();
            value=row[0][(colon+1)..].Trim();
        }
        else
        {
            if(row.Length<2||row.Skip(2).Any(s=>!string.IsNullOrWhiteSpace(s)))return false;
            label=row[0].Trim().TrimEnd(':').ToLowerInvariant();
            value=row[1].Trim();
        }
        return label is ("konto" or "kontonummer" or "personkonto" or "bank" or "valuta" or "clearingnummer" or "account" or "account number" or "currency")
            &&value.Length is >0 and <=100&&!value.Any(char.IsControl);
    }

    private static string? MetadataKey(string label)=>label switch
    {
        "konto" or "kontonummer" or "personkonto" or "account" or "account number"=>"account",
        "clearingnummer" or "clearing" or "clearing number"=>"clearing",
        "valuta" or "currency"=>"currency",
        "bank"=>"bank",
        _=>null
    };

    // Bank exports often put title, holder, period and account lines above the table. Only short
    // rows (at most two filled cells) before the first wide row are skipped; a transaction has more.
    private static (int Header,IReadOnlyDictionary<string,string>? Metadata) ExcelPreamble(List<string[]> rows)
    {
        var metadata=new Dictionary<string,string>(StringComparer.Ordinal);
        for(var i=0;i<rows.Count&&i<=12;i++)
        {
            var filled=rows[i].Where(c=>!string.IsNullOrWhiteSpace(c)).ToArray();
            if(filled.Length>=3)return (i,metadata.Count==0?null:metadata);
            foreach(var cell in filled)
            {
                var colon=cell.IndexOf(':');
                if(colon<=0||MetadataKey(cell[..colon].Trim().ToLowerInvariant()) is not { } key)continue;
                var value=cell[(colon+1)..].Trim();
                if(value.Length is <1 or >100||value.Any(char.IsControl)||key=="currency"&&value!="SEK")return (-1,null);
                if(metadata.TryGetValue(key,out var seen)&&seen!=value)return (-1,null);
                metadata[key]=value;
            }
        }
        return (-1,null);
    }

    private static BankTable? Make(List<string[]> rows,string layout,IReadOnlyDictionary<string,string>? metadata=null)
    {
        if(rows.Count<2)return null;
        // Generic transport normalization, never discard populated cells.
        if((layout.StartsWith("csv:",StringComparison.Ordinal)||layout.StartsWith("excel",StringComparison.Ordinal))&&
            rows.All(r=>r.Length==rows[0].Length))
        {
            var width=rows[0].Length;
            while(width>3&&rows.All(r=>string.IsNullOrWhiteSpace(r[width-1])))width--;
            if(width!=rows[0].Length)
            {
                rows=rows.Select(r=>r.Take(width).ToArray()).ToList();
                layout+=":empty-tail";
            }
        }
        var headers=rows[0].Select(s=>s.Trim().Normalize(NormalizationForm.FormKC).ToLowerInvariant()).ToArray();
        if(headers.Length is <3 or >32 || headers.Any(h=>h.Length is <1 or >80||h.Any(char.IsControl)) ||
            headers.Distinct(StringComparer.Ordinal).Count()!=headers.Length ||
            rows.Skip(1).Any(row=>row.Length!=headers.Length||row.Any(s=>s.Length>1000||s.Any(char.IsControl))))return null;
        // Only the structural digest is shared. No header text/values in registry.
        var sig=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new[]{layout}.Concat(headers).ToArray()))));
        return new(sig,headers,rows.Skip(1).ToArray(),layout,metadata);
    }

}
