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
        foreach(var delimiter in new[]{";",",","\t","|"})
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

    private static BankTable? Make(List<string[]> rows,string layout)
    {
        if(rows.Count<2)return null;
        // Generic transport normalization, never discard populated cells.
        if(layout.StartsWith("csv:",StringComparison.Ordinal)&&rows.All(r=>r.Length==rows[0].Length))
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
        return new(sig,headers,rows.Skip(1).ToArray(),layout);
    }

}
