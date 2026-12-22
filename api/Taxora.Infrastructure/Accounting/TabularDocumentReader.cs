using System.Globalization;
using System.IO.Compression;
using System.Text;
using ExcelDataReader;
using Microsoft.VisualBasic.FileIO;

namespace Taxora.Api.Accounting;

// Format-neutral, bounded source inspection. This layer does not classify fields,
// identify banks, execute formulas or decide what may be discarded for import.
public static class TabularDocumentReader
{
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    private static readonly string[] Delimiters=[";",",","\t","|","^","~"];
    public sealed record Row(int Index,string[] Cells,bool ProjectionCompatible=true);
    public sealed record Source(int Index,string Name,string? Delimiter,bool SeparatorDirective,int ColumnCount,Row[] Rows)
    {
        public int PopulatedRows=>Rows.Count(r=>r.Cells.Any(c=>!string.IsNullOrWhiteSpace(c)));
    }
    public sealed record Document(Source[] Sources,string? Error);
    public sealed record WindowCell(int Column,string Value,bool Truncated);
    public sealed record WindowRow(int Row,int ColumnCount,WindowCell[] Cells);
    public sealed record Window(int Source,int StartRow,int StartColumn,int TotalRows,int TotalColumns,WindowRow[] Rows);

    public static Document Read(byte[] bytes,string extension)
    {
        if(bytes.Length is <1 or >2_000_000)return new([],"file_size");
        return extension switch
        {
            ".xlsx" or ".xls"=>ReadWorkbook(bytes,extension),
            ".csv" or ".tsv"=>ReadDelimited(bytes,extension),
            _=>new([],"unsupported_format")
        };
    }

    // Window requests cannot trigger another parse, access another file, or
    // request unbounded payloads. Truncation is explicit, never used for import.
    public static Window? ReadWindow(Document document,int source,int startRow,int rowCount,int startColumn,int columnCount)
    {
        if(source<0||source>=document.Sources.Length||startRow<0||startColumn<0||
           rowCount is <1 or >12||columnCount is <1 or >12)return null;
        var item=document.Sources[source];
        if(startRow>=item.Rows.Length||startColumn>=item.ColumnCount)return null;
        var rows=item.Rows.Skip(startRow).Take(rowCount).Select(r=>new WindowRow(r.Index,r.Cells.Length,
            r.Cells.Skip(startColumn).Take(columnCount).Select((v,i)=>new WindowCell(startColumn+i,
                v.Length>160?v[..160]:v,v.Length>160)).ToArray())).ToArray();
        return new(source,startRow,startColumn,item.Rows.Length,item.ColumnCount,rows);
    }

    private static Document ReadWorkbook(byte[] bytes,string extension)
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            using var stream=new MemoryStream(bytes,false);
            if(extension==".xlsx" && BankWorkbookImport.IsXlsx(bytes))
            {
                using(var archive=new ZipArchive(stream,ZipArchiveMode.Read,true))
                    if(archive.Entries.Count>200||archive.Entries.Sum(e=>e.Length)>32_000_000L)
                        return new([],"file_size");
                stream.Position=0;
            }
            else if(extension!=".xls"||!bytes.AsSpan().StartsWith(new byte[]{0xd0,0xcf,0x11,0xe0,0xa1,0xb1,0x1a,0xe1}))
                return new([],"invalid_workbook");

            using var excel=ExcelReaderFactory.CreateReader(stream);
            if(excel.ResultsCount is <1 or >32)return new([],"sheet_limit");
            var sources=new List<Source>();
            int physicalRows=0,cells=0,characters=0;
            do
            {
                if(excel.FieldCount>128)return new([],"column_limit");
                var rows=new List<Row>();
                int width=excel.FieldCount;
                while(excel.Read())
                {
                    if(++physicalRows>5100)return new([],"row_limit");
                    if(excel.FieldCount>128)return new([],"column_limit");
                    if((cells+=excel.FieldCount)>500_000)return new([],"cell_limit");
                    var values=new string[excel.FieldCount];
                    bool projectionCompatible=true;
                    for(var i=0;i<values.Length;i++)
                    {
                        var value=excel.GetValue(i);
                        // Preserve the actual decoded content, including types that
                        // the strict financial table projector cannot consume.
                        values[i]=value switch
                        {
                            null=>"",
                            string s=>s,
                            DateTime d when d.TimeOfDay==TimeSpan.Zero=>d.ToString("yyyy-MM-dd",Inv),
                            DateTime d=>d.ToString("O",Inv),
                            double n when double.IsFinite(n)=>n.ToString("R",Inv),
                            int n=>n.ToString(Inv),
                            decimal n=>n.ToString(Inv),
                            bool b=>b?"true":"false",
                            TimeSpan time=>time.ToString("c",Inv),
                            _=>throw new FormatException("Invalid workbook cell")
                        };
                        if((value is bool or TimeSpan)||(value is DateTime d2&&d2.TimeOfDay!=TimeSpan.Zero))
                            projectionCompatible=false;
                        if(values[i].Length>8192||(characters+=values[i].Length)>8_000_000)
                            return new([],"cell_text_limit");
                    }
                    width=Math.Max(width,values.Length);
                    rows.Add(new(rows.Count,values,projectionCompatible));
                }
                sources.Add(new(sources.Count,excel.Name,null,false,width,rows.ToArray()));
            }while(excel.NextResult());
            return new(sources.ToArray(),null);
        }
        catch(Exception ex) when(ex is not OutOfMemoryException and not OperationCanceledException)
        {return new([],"invalid_workbook");}
    }

    internal static (string Text,string Encoding) DecodeDelimited(byte[] bytes)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        if(bytes.AsSpan().StartsWith(new byte[]{0xff,0xfe}))
            return (new UnicodeEncoding(false,true,true).GetString(bytes,2,bytes.Length-2),"UTF-16 LE");
        if(bytes.AsSpan().StartsWith(new byte[]{0xfe,0xff}))
            return (new UnicodeEncoding(true,true,true).GetString(bytes,2,bytes.Length-2),"UTF-16 BE");
        try{return (new UTF8Encoding(false,true).GetString(bytes).TrimStart('\uFEFF'),"UTF-8");}
        catch(DecoderFallbackException){return (Encoding.GetEncoding(1252).GetString(bytes),"Windows-1252");}
    }

    private static Document ReadDelimited(byte[] bytes,string extension)
    {
        if(bytes.Length>1_000_000)return new([],"file_size");
        string text;try{(text,_)=DecodeDelimited(bytes);}catch(DecoderFallbackException){return new([],"invalid_encoding");}
        if(text.Contains('\0'))return new([],"invalid_delimited");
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
        var result=new List<Source>();
        var delimiters=declared is not null?new[]{declared}:extension==".tsv"?new[]{"\t"}:Delimiters;
        foreach(var delimiter in delimiters)
        {
            try
            {
                using var reader=new TextFieldParser(new StringReader(text));
                reader.SetDelimiters(delimiter);reader.HasFieldsEnclosedInQuotes=true;reader.TrimWhiteSpace=false;
                var rows=new List<Row>();
                int cells=0,characters=0;
                while(!reader.EndOfData)
                {
                    var row=reader.ReadFields();
                    if(row is null||rows.Count>=5001||row.Length>128||(cells+=row.Length)>500_000||
                       row.Any(v=>v.Length>8192)||(characters+=row.Sum(v=>v.Length))>8_000_000)
                        throw new FormatException();
                    rows.Add(new(rows.Count,row));
                }
                if(rows.Count>0)result.Add(new(result.Count,extension==".tsv"?"TSV":"CSV",delimiter,
                    declared is not null,rows.Max(r=>r.Cells.Length),rows.ToArray()));
            }
            catch(Exception ex) when(ex is FormatException or MalformedLineException or ArgumentException){}
        }
        return result.Count==0?new([],"invalid_or_delimited_limit"):new(result.ToArray(),null);
    }
}
