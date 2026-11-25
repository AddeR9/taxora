using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using ExcelDataReader;

namespace Taxora.Api.Accounting;

// Preserve the original; extract a bounded snapshot of cached cell values only.
// No formula evaluation, macro execution, external link fetching or silent truncation.
public static class AccountingSpreadsheet
{
    public const string Xls = "application/vnd.ms-excel";
    public const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private const int MaxAnalysisBytes = 10 * 1024 * 1024;
    private const int MaxRows = 1000, MaxColumns = 100, MaxSheets = 12, MaxChars = 80000;
    private const long MaxExpandedBytes = 64L * 1024 * 1024;

    public static bool IsSpreadsheet(string type) => type is Xls or Xlsx;

    public static string? Detect(byte[] bytes, string name)
    {
        var ext = Path.GetExtension(name);
        if (ext.Equals(".xls", StringComparison.OrdinalIgnoreCase) &&
            bytes.AsSpan().StartsWith(new byte[] { 0xd0, 0xcf, 0x11, 0xe0, 0xa1, 0xb1, 0x1a, 0xe1 }))
            return Xls;
        if (!ext.Equals(".xlsx", StringComparison.OrdinalIgnoreCase) ||
            !bytes.AsSpan().StartsWith(new byte[] { 0x50, 0x4b, 0x03, 0x04 })) return null;
        try
        {
            using var archive = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
            ValidateArchive(archive);
            return Xlsx;
        }
        catch (InvalidDataException) { return null; }
        catch (IOException) { return null; }
    }

    private static void ValidateArchive(ZipArchive archive)
    {
        if (archive.Entries.Count > 2000 || archive.GetEntry("[Content_Types].xml") is null ||
            archive.GetEntry("xl/workbook.xml") is null)
            throw new InvalidDataException("Unsupported workbook");
        long total = 0;
        foreach (var entry in archive.Entries)
        {
            if (entry.Length < 0 || entry.Length > MaxExpandedBytes ||
                total > MaxExpandedBytes - entry.Length)
                throw new InvalidDataException("Workbook expansion limit");
            total += entry.Length;
            if (entry.FullName.EndsWith("vbaProject.bin", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Macro workbook not supported");
        }
    }

    public static string Read(byte[] bytes, string type, CancellationToken ct)
    {
        if (!IsSpreadsheet(type) || bytes.Length > MaxAnalysisBytes)
            throw new InvalidDataException("Workbook analysis size limit");
        if (type == Xlsx)
        {
            using var archive = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
            ValidateArchive(archive);
        }
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        using var stream = new MemoryStream(bytes, writable: false);
        using var reader = ExcelReaderFactory.CreateReader(stream);
        var text = new StringBuilder("Spreadsheet cached cell values (JSON rows; null = blank). No formula evaluation.\n");
        int sheets = 0, rows = 0;
        do
        {
            ct.ThrowIfCancellationRequested();
            if (++sheets > MaxSheets || reader.FieldCount > MaxColumns)
                throw new InvalidDataException("Workbook dimension limit");
            text.Append("Sheet: ").AppendLine(JsonSerializer.Serialize(reader.Name));
            if (text.Length > MaxChars) throw new InvalidDataException("Workbook text limit");
            while (reader.Read())
            {
                ct.ThrowIfCancellationRequested();
                if (++rows > MaxRows || reader.FieldCount > MaxColumns)
                    throw new InvalidDataException("Workbook dimension limit");
                var values = new object?[reader.FieldCount];
                bool nonempty = false;
                for (int i = 0; i < values.Length; i++)
                {
                    var value = reader.GetValue(i);
                    values[i] = value switch
                    {
                        null => null,
                        DateTime date => date.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
                        TimeSpan time => time.ToString("c", CultureInfo.InvariantCulture),
                        double number when !double.IsFinite(number) => null,
                        _ => value
                    };
                    if (values[i] is string str && str.Length > 4000)
                        throw new InvalidDataException("Workbook cell text limit");
                    nonempty |= values[i] is not null && !Equals(values[i], "");
                }
                if (!nonempty) continue;
                text.Append(rows).Append(": ").AppendLine(JsonSerializer.Serialize(values));
                if (text.Length > MaxChars) throw new InvalidDataException("Workbook text limit");
            }
        } while (reader.NextResult());
        if (rows == 0) throw new InvalidDataException("Empty workbook");
        return text.ToString();
    }
}
