using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.VisualBasic.FileIO;

namespace Taxora.Api.Accounting;

public sealed record BankCsvRow(DateOnly BookingDate, string Description, decimal Amount);
public sealed record BankCsvResult(IReadOnlyList<BankCsvRow> Rows, string? Fingerprint, string? Error);
public static class BankCsvImport
{
    public const int MaxCharacters = 1_000_000;
    public const int MaxRows = 5000;

    // Explicit, bank-independent interchange format. Never guess a native bank export.
    // UTF-8 text, semicolon delimiter, ISO date, signed SEK amount with dot or comma decimals.
    public static BankCsvResult Parse(string? csv, DateOnly start, DateOnly end, DateOnly today)
    {
        static BankCsvResult Invalid(string error) => new(Array.Empty<BankCsvRow>(), null, error);
        if (start.Year < 2000 || end < start || end > today || end.DayNumber - start.DayNumber > 365)
            return Invalid("invalid_period");
        if (string.IsNullOrWhiteSpace(csv) || csv.Length > MaxCharacters ||
            csv.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t')))
            return Invalid("invalid_file");
        using var parser = new TextFieldParser(new StringReader(csv.TrimStart('\uFEFF')));
        parser.SetDelimiters(";");
        parser.HasFieldsEnclosedInQuotes = true;
        parser.TrimWhiteSpace = false;
        var rows = new List<BankCsvRow>();
        try
        {
            var header = parser.ReadFields();
            if (header is null || !header.SequenceEqual(new[] { "date", "description", "amount" }))
                return Invalid("unsupported_header");
            while (!parser.EndOfData)
            {
                var fields = parser.ReadFields();
                if (fields is not { Length: 3 } || rows.Count >= MaxRows)
                    return Invalid("invalid_row_or_limit");
                if (!DateOnly.TryParseExact(fields[0], "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var date) || date < start || date > end)
                    return Invalid("invalid_date");
                var description = fields[1];
                if (string.IsNullOrWhiteSpace(description) || description.Length > 500 || description.Any(char.IsControl))
                    return Invalid("invalid_description");
                if (!Regex.IsMatch(fields[2], @"^[+-]?[0-9]{1,14}([.,][0-9]{1,2})?$") ||
                    !decimal.TryParse(fields[2].Replace(',', '.'), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture, out var amount) || amount == 0m)
                    return Invalid("invalid_amount");
                rows.Add(new(date, description, amount));
            }
        }
        catch (MalformedLineException) { return Invalid("invalid_csv"); }
        // Canonical multiset: row order and decimal punctuation do not matter; multiplicity does.
        var canonical = rows.Select(r => JsonSerializer.Serialize(new[] {
            r.BookingDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            r.Description, r.Amount.ToString("0.00", CultureInfo.InvariantCulture)
        })).OrderBy(x => x, StringComparer.Ordinal);
        var fingerprintInput = "bank-csv-v1|SEK|" + start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            + "|" + end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "\n" + string.Join("\n", canonical);
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprintInput)));
        return new(rows.AsReadOnly(), fingerprint, null);
    }
}
