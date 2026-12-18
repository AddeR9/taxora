using System.IO.Compression;

namespace Taxora.Api.Accounting;

// Ingress guard for the disposable, admin-only document test. The file is never
// executed, persisted, rendered inline or used for accounting.
internal static class DocumentBlindTestInput
{
    internal const int MaxBytes=5*1024*1024;
    internal static bool Supported(string ext)=>ext is
        ".pdf" or ".jpg" or ".jpeg" or ".png" or ".webp" or ".xls" or ".xlsx" or ".csv" or ".tsv" or ".txt" or ".docx";
    internal static bool Matches(byte[] bytes,string ext)
    {
        if(bytes.Length is 0 or >MaxBytes||!Supported(ext))return false;
        var span=bytes.AsSpan();
        return ext switch
        {
            ".pdf"=>span.StartsWith("%PDF-"u8),
            ".jpg" or ".jpeg"=>span.StartsWith(new byte[]{0xff,0xd8,0xff}),
            ".png"=>span.StartsWith(new byte[]{0x89,0x50,0x4e,0x47,0x0d,0x0a,0x1a,0x0a}),
            ".webp"=>span.Length>=12&&span.StartsWith("RIFF"u8)&&span.Slice(8,4).SequenceEqual("WEBP"u8),
            ".xls"=>span.StartsWith(new byte[]{0xd0,0xcf,0x11,0xe0,0xa1,0xb1,0x1a,0xe1}),
            ".xlsx" or ".docx"=>OfficeContainer(bytes,ext),
            ".csv" or ".tsv" or ".txt"=>BankDocumentReader.IsCsvText(bytes),
            _=>false
        };
    }

    private static bool OfficeContainer(byte[] bytes,string ext)
    {
        try
        {
            using var stream=new MemoryStream(bytes,false);
            using var zip=new ZipArchive(stream,ZipArchiveMode.Read);
            if(zip.Entries.Count>2000)return false;
            long expanded=0;
            foreach(var entry in zip.Entries)
            {
                if(entry.Length<0||entry.Length>32*1024*1024-expanded)return false;
                expanded+=entry.Length;
            }
            return zip.GetEntry("[Content_Types].xml") is not null&&
                zip.GetEntry(ext==".xlsx"?"xl/workbook.xml":"word/document.xml") is not null;
        }
        catch(InvalidDataException){return false;}
    }
}
