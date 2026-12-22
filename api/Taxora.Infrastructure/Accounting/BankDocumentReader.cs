using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Taxora.Api.Accounting;

// Transport layer: lossless table candidates, no bank-specific interpretation.
public static class BankDocumentReader
{
    // Admin-only diagnostic. Raw inspection is not sent by the legacy AI path.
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
    private static (string Text,string Encoding) DecodeCsv(byte[] bytes)=>TabularDocumentReader.DecodeDelimited(bytes);
    public static BankTableRead Read(byte[] bytes,string extension)
    {
        if(bytes.Length is <1 or >2_000_000)return new(null,"file_size");
        if(extension==".csv")
        {
            var candidates=Candidates(bytes,extension);
            return candidates.Length==1?new(candidates[0],null):new(null,"unsupported_table");
        }
        if(extension is not (".xls" or ".xlsx"))return new(null,"unsupported_table");

        var document=TabularDocumentReader.Read(bytes,extension);
        if(document.Error is not null)return new(null,document.Error);
        var populated=document.Sources.Where(s=>s.PopulatedRows>0).ToArray();
        // Never silently import only one of multiple populated worksheets.
        // All of them remain available for the source-inspection tools.
        if(populated.Length!=1)return new(null,populated.Length>1?"multiple_populated_sheets":"unsupported_table");
        var source=populated[0];
        var rows=source.Rows.Where(r=>r.Cells.Any(c=>!string.IsNullOrWhiteSpace(c))).ToArray();
        if(rows.Length>5001)return new(null,"row_limit");
        if(rows.Any(r=>!r.ProjectionCompatible))return new(null,"unsupported_cell_type");
        var list=rows.Select(r=>r.Cells).ToList();
        if(list.Count<2||list.Any(r=>r.Length!=list[0].Length))return new(null,"unsupported_table");
        var layout=document.Sources.Length==1?"excel":"excel:single-populated-sheet";

        // Trim only columns which are empty across the entire worksheet.
        var left=0;var right=list[0].Length;
        while(right-left>3&&list.All(r=>string.IsNullOrWhiteSpace(r[left])))left++;
        while(right-left>3&&list.All(r=>string.IsNullOrWhiteSpace(r[right-1])))right--;
        if(left>0||right!=list[0].Length)
        {
            list=list.Select(r=>r.Skip(left).Take(right-left).ToArray()).ToList();
            layout+=":empty-edges";
        }

        // Retain every nonempty row except a generic, recognized metadata prefix.
        // An unknown or malformed preamble is inspectable but never skipped.
        var header=HeaderRecord(list);
        if(header<0||header>=list.Count)return new(null,"unsupported_table");
        if(header>0){list=list.Skip(header).ToList();layout+=":metadata";}
        var table=Make(list,layout);
        return table is null?new(null,"unsupported_table"):new(table,null);
    }
    // Bounded declarative CSV recipe: no code execution or arbitrary row deletion.
    public sealed record CsvRecipe(string Delimiter,int HeaderRecord);
    public sealed record CsvProbe(string Delimiter,int HeaderRecord,string[][] Records);
    private static readonly string[] Delimiters=[";",",","\t","|","^","~"];
    private sealed record CsvRecords(string Delimiter,List<string[]> Rows,bool Directive);
    private static CsvRecords[] ReadCsvRecords(byte[] bytes)
        =>TabularDocumentReader.Read(bytes,".csv").Sources
            .Where(s=>s.Delimiter is not null&&s.ColumnCount<=32)
            .Select(s=>new CsvRecords(s.Delimiter!,s.Rows.Select(r=>r.Cells).ToList(),s.SeparatorDirective)).ToArray();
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
        return Make(records.Rows.Skip(index).ToList(),layout);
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
