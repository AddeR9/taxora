namespace Taxora.Api.Accounting;

// Transport only: the caller owns authorization, original-file validation,
// purpose limitation and size checks at ingress. Never use a customer filename.
public static class DocumentAiInput
{
    private sealed record Format(string Extension,string MediaType,bool Image=false);
    private static readonly Format[] Formats =
    [
        new(".pdf","application/pdf"),
        new(".jpg","image/jpeg",true),
        new(".jpeg","image/jpeg",true),
        new(".png","image/png",true),
        new(".webp","image/webp",true),
        new(".xls","application/vnd.ms-excel"),
        new(".xlsx","application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"),
        new(".csv","text/csv"),
        new(".tsv","text/tab-separated-values"),
        new(".txt","text/plain"),
        new(".docx","application/vnd.openxmlformats-officedocument.wordprocessingml.document")
    ];

    public static object ByExtension(byte[] bytes,string extension) =>
        Create(bytes,Formats.FirstOrDefault(f=>string.Equals(f.Extension,extension,StringComparison.OrdinalIgnoreCase)));

    public static object ByMediaType(byte[] bytes,string contentType) =>
        Create(bytes,Formats.FirstOrDefault(f=>string.Equals(f.MediaType,contentType,StringComparison.OrdinalIgnoreCase)));

    private static object Create(byte[] bytes,Format? format)
    {
        if(format is null)throw new NotSupportedException("Unsupported AI document format");
        if(bytes.Length==0 || bytes.Length>10*1024*1024)throw new InvalidDataException("AI document size limit");
        var data="data:"+format.MediaType+";base64,"+Convert.ToBase64String(bytes);
        if(format.Image)return new{type="input_image",image_url=data};
        return new{type="input_file",filename="document"+format.Extension,file_data=data};
    }
}
