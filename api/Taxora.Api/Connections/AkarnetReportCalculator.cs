using System.Globalization;
using System.Security.Cryptography;
using ExcelDataReader;
using Taxora.Api.Data;

namespace Taxora.Api.Connections;

public sealed record AkarnetSummary(
    int ShiftCount, int PaidCount, decimal PaidGross, decimal PaidNet,
    decimal PaidVat, int BomCount, decimal BomGross);

/// <summary>Auditable source-file totals. No inferred payout or platform fees.</summary>
public static class AkarnetReportCalculator
{
    static AkarnetReportCalculator() =>
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);

    // Manual uploads are recognized by their schema, never authenticated by their
    // filename, company text or ServiceNumber. Period is a candidate, not proof of completeness.
    public static DateOnly? InspectManualUpload(byte[] bytes, bool xlsx, DateOnly today)
    {
        if (bytes.Length == 0 || bytes.Length > 25 * 1024 * 1024)
            throw new InvalidDataException("Invalid report size");
        using var stream = new MemoryStream(bytes, writable: false);
        if (xlsx)
        {
            using var archive = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Read, leaveOpen: true);
            if (archive.Entries.Count > 2000 || archive.Entries.Sum(e => e.Length) > 100L * 1024 * 1024 ||
                archive.GetEntry("xl/workbook.xml") is null)
                throw new InvalidDataException("Unsupported workbook");
            stream.Position = 0;
        }
        using var reader = ExcelReaderFactory.CreateReader(stream);
        if (!reader.Read() || reader.FieldCount > 256 || reader.RowCount > 200000)
            throw new InvalidDataException("Invalid workbook dimensions");
        var headers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < reader.FieldCount; i++)
        {
            var header = reader.GetValue(i)?.ToString()?.Trim();
            if (!string.IsNullOrEmpty(header) && !headers.TryAdd(header, i))
                throw new InvalidDataException("Duplicate header");
        }
        var required = new[] { "Shift", "CarRegisterNumber", "Company", "Driver",
            "ShiftStartTime", "ShiftEndTime", "PaymentType", "Price", "VatPercent",
            "VatNetto", "VatAmount", "VatBrutto", "Waste" };
        if (required.Any(name => !headers.ContainsKey(name)))
            throw new InvalidDataException("Unknown Åkarnet format");
        DateOnly? period = null;
        bool uncertain = false;
        int rows = 0;
        while (reader.Read())
        {
            if (++rows > 200000) throw new InvalidDataException("Too many rows");
            if (Enumerable.Range(0, reader.FieldCount).All(i => string.IsNullOrWhiteSpace(reader.GetValue(i)?.ToString())))
                continue;
            foreach (var key in new[] { "ShiftStartTime", "ShiftEndTime" })
            {
                var value = reader.GetValue(headers[key]);
                DateTime timestamp;
                if (value is DateTime date) timestamp = date;
                else if (!DateTime.TryParseExact(value?.ToString(), new[] { "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd" },
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out timestamp))
                { uncertain = true; continue; }
                var day = DateOnly.FromDateTime(timestamp);
                var candidate = new DateOnly(day.Year, day.Month, 1);
                if (day > today || day.Year < today.Year - 2) uncertain = true;
                if (period.HasValue && period.Value != candidate) uncertain = true;
                period ??= candidate;
            }
        }
        if (reader.NextResult()) throw new InvalidDataException("Unexpected additional worksheet");
        return uncertain ? null : period;
    }

    public static AkarnetSummary Calculate(string path, string expectedSha256)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length == 0 || stream.Length > 50 * 1024 * 1024)
            throw new InvalidDataException("Invalid report size");
        var hash = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        if (!string.Equals(hash, expectedSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Report checksum mismatch");
        stream.Position = 0;
        using var reader = ExcelReaderFactory.CreateReader(stream);
        if (!reader.Read()) throw new InvalidDataException("Missing header row");
        var headers = Enumerable.Range(0, reader.FieldCount)
            .ToDictionary(i => reader.GetValue(i)?.ToString()?.Trim() ?? "", i => i,
                StringComparer.OrdinalIgnoreCase);
        var needed = new[] { "Shift", "PaymentType", "Price", "VatPercent",
            "VatNetto", "VatAmount", "VatBrutto", "Waste" };
        if (needed.Any(name => !headers.ContainsKey(name)))
            throw new InvalidDataException("Unknown Åkarnet format");
        object? Cell(string key) => reader.GetValue(headers[key]);
        static decimal Amount(object? val)
        {
            if (val is null || val is DBNull) return 0m;
            if (val is double d) return Convert.ToDecimal(d);
            if (val is float f) return Convert.ToDecimal(f);
            if (val is decimal dec) return dec;
            if (val is int or long or short) return Convert.ToDecimal(val);
            if (decimal.TryParse(val.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var n))
                return n;
            throw new InvalidDataException("Invalid numeric amount");
        }
        static decimal Money(decimal n) => decimal.Round(n, 2, MidpointRounding.AwayFromZero);
        int paidCount = 0, bomCount = 0;
        decimal paidGross = 0, paidNet = 0, paidVat = 0, bomGross = 0;
        var shifts = new HashSet<string>(StringComparer.Ordinal);
        while (reader.Read())
        {
            // Some exports contain fully blank trailing lines.
            if (Enumerable.Range(0, reader.FieldCount).All(i => reader.GetValue(i) is null))
                continue;
            var shift = Cell("Shift")?.ToString()?.Trim();
            if (!string.IsNullOrWhiteSpace(shift)) shifts.Add(shift);
            var type = Cell("PaymentType")?.ToString()?.Trim() ?? "";
            var price = Amount(Cell("Price"));
            var net = Amount(Cell("VatNetto"));
            var vat = Amount(Cell("VatAmount"));
            var gross = Amount(Cell("VatBrutto"));
            var waste = Amount(Cell("Waste"));
            if (type.Equals("Appbetalning", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(shift) || Amount(Cell("VatPercent")) != 6 ||
                    Math.Abs(Money(net + vat) - Money(gross)) > 0.02m ||
                    Math.Abs(Money(price) - Money(gross)) > 0.02m || waste != 0)
                    throw new InvalidDataException("Invalid app payment");
                paidCount++;
                paidGross += gross;
                paidNet += net;
                paidVat += vat;
            }
            else if (type.Equals("Bom", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(shift) ||
                    Math.Abs(Money(price) - Money(waste)) > 0.02m)
                    throw new InvalidDataException("Invalid bom record");
                bomCount++;
                bomGross += waste;
            }
            else if (price != 0 || gross != 0 || vat != 0 || net != 0 || waste != 0)
                throw new InvalidDataException("Unknown nonzero payment type");
        }
        return new AkarnetSummary(shifts.Count, paidCount,
            Money(paidGross), Money(paidNet), Money(paidVat), bomCount, Money(bomGross));
    }

    /// <summary>
    /// Accept only the known Åkarnet shift-export schema with a header row and
    /// no populated data rows. An empty or malformed Excel file is NOT proof.
    /// ServiceNumber is optional: genuinely empty reports may omit it entirely.
    /// Never use ServiceNr to authorize or identify an Åkarnet organization.
    /// </summary>
    public static bool IsVerifiedEmptyExport(string path, string expectedSha256)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length <= 0 || stream.Length > 50 * 1024 * 1024)
            throw new InvalidDataException("Invalid report size");
        var actualHash = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        if (!string.Equals(actualHash, expectedSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Report checksum mismatch");
        stream.Position = 0;
        using var reader = ExcelReaderFactory.CreateReader(stream);
        if (!reader.Read()) throw new InvalidDataException("Missing header row");
        var header = Enumerable.Range(0, reader.FieldCount)
            .Select(i => reader.GetValue(i)?.ToString()?.Trim() ?? "").ToArray();
        var required = new[] {
            "Shift", "CarRegisterNumber", "Company",
            "Driver", "ShiftStartTime", "ShiftEndTime"
        };
        if (required.Any(name => !header.Contains(name, StringComparer.OrdinalIgnoreCase)))
            throw new InvalidDataException("Unknown Åkarnet shift export schema");
        while (reader.Read())
        {
            if (Enumerable.Range(0, reader.FieldCount)
                .Any(i => reader.GetValue(i) is object value &&
                    !string.IsNullOrWhiteSpace(value.ToString())))
                return false;
        }
        // Unexpected extra worksheets mean this is not the observed single-sheet export.
        if (reader.NextResult())
            throw new InvalidDataException("Unexpected additional worksheet");
        return true;
    }

    public static string? VerifiedPath(IWebHostEnvironment env, SourceDocument doc)
    {
        DirectoryInfo? root = new(env.ContentRootPath);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "integrations", "akarnet")))
            root = root.Parent;
        if (root is null) return null;
        var folder = Path.GetFullPath(Path.Combine(root.FullName, ".local", "akarnet", "portal-import"));
        var path = Path.GetFullPath(Path.Combine(root.FullName, doc.LocalStorageKey));
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return path.StartsWith(folder + Path.DirectorySeparatorChar, comparison) &&
            File.Exists(path) && (Path.GetExtension(path).Equals(".xls", StringComparison.OrdinalIgnoreCase) ||
            Path.GetExtension(path).Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
            ? path : null;
    }
}
