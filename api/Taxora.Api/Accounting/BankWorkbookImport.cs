using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using ExcelDataReader;

namespace Taxora.Api.Accounting;

// Approved templates describe layout, never transaction values. Future AI proposals
// must be reviewed before registering a template. Unknown files fail closed.
public sealed record BankWorkbookTemplate(string Id, string Sheet, string[] Header, int HeaderRow,
    int DateColumn, int DescriptionColumn, int AmountColumn, int BalanceColumn, bool Descending);
public sealed record BankWorkbookResult(bool Candidate, string? Format, DateOnly? Start, DateOnly? End,
    string? Csv, int Count, string? Error, string? AccountReference = null);

public static class BankWorkbookImport
{
    public const int MaxBytes = 2_000_000;
    private static readonly BankWorkbookTemplate Skandia = new("skandia-v1", "Kontoutdrag",
        new[] { "Bokf. datum", "Beskrivning", "Belopp", "Saldo" }, 3, 0, 1, 2, 3, true);
    // Explicit approved registry; do not infer mappings from arbitrary AI output.
    private static readonly BankWorkbookTemplate[] Templates = { Skandia };
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public static BankWorkbookResult Invalid(bool candidate, string code) => new(candidate, null, null, null, null, 0, code);
    public static bool IsXlsx(byte[] bytes) => bytes.AsSpan().StartsWith(new byte[]{0x50,0x4b,0x03,0x04});
    public static byte[]? Decode(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > ((MaxBytes+2)/3)*4) return null;
        try { var bytes=Convert.FromBase64String(text); return bytes.Length is > 0 and <= MaxBytes ? bytes : null; }
        catch (FormatException) { return null; }
    }
    public static BankWorkbookResult Read(byte[] bytes, DateOnly today)
    {
        if(bytes.Length is <= 0 or > MaxBytes) return Invalid(false,"bank_file_size");
        bool candidate=false;
        try
        {
            using var stream=new MemoryStream(bytes,false);
            if(IsXlsx(bytes))
            {
                using(var archive=new ZipArchive(stream,ZipArchiveMode.Read,true))
                {
                    if(archive.Entries.Count>200 || archive.Entries.Sum(e=>e.Length)>32_000_000L)
                        return Invalid(false,"bank_file_size");
                }
                stream.Position=0;
            }
            else if(!bytes.AsSpan().StartsWith(new byte[]{0xd0,0xcf,0x11,0xe0,0xa1,0xb1,0x1a,0xe1}))
                return Invalid(false,"invalid_workbook");
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            using var reader=ExcelReaderFactory.CreateReader(stream);
            candidate=string.Equals(reader.Name,"Kontoutdrag",StringComparison.OrdinalIgnoreCase);
            if(!candidate) return Invalid(false,"unsupported_bank_format");
            if(reader.ResultsCount!=1 || reader.FieldCount>32) return Invalid(true,"unsupported_bank_format");
            var rows=new List<object?[]>();
            while(reader.Read())
            {
                if(rows.Count>=BankCsvImport.MaxRows+100) return Invalid(true,"invalid_row_or_limit");
                rows.Add(Enumerable.Range(0,reader.FieldCount).Select(i=>reader.GetValue(i)).ToArray());
            }
            return ParseRows(reader.Name,rows,today);
        }
        catch(Exception ex) when(ex is not OutOfMemoryException and not OperationCanceledException)
        { return Invalid(candidate,"invalid_workbook"); }
    }
    private static bool Blank(object? value)=>value is null || value is string s && string.IsNullOrWhiteSpace(s);
    private static object? Cell(object?[] row,int index)=>index<row.Length?row[index]:null;
    private static bool Text(object? value,string expected)=>value is string s && s.Trim()==expected;
    private static bool TryDate(object? value,out DateOnly date)
    {
        if(value is DateTime dt && dt.TimeOfDay==TimeSpan.Zero){date=DateOnly.FromDateTime(dt);return true;}
        return DateOnly.TryParseExact(value as string,"yyyy-MM-dd",Inv,DateTimeStyles.None,out date);
    }
    private static bool TryMoney(object? value,out decimal amount)
    {
        amount=0;
        if(value is double d && double.IsFinite(d)) amount=Convert.ToDecimal(d);
        else if(value is int i) amount=i;
        else if(value is decimal m) amount=m;
        else if(value is string s && Regex.IsMatch(s,@"^[+-]?[0-9]{1,14}([.,][0-9]{1,2})?$"))
        { if(!decimal.TryParse(s.Replace(',','.'),NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,Inv,out amount))return false; }
        else return false;
        return Math.Abs(amount)<100_000_000_000_000m && decimal.Round(amount,2)==amount;
    }
    // Only the explicit account field in an approved template may establish identity.
    // Preserve leading zeros in text, never use a filename or the last four digits.
    public static string? NormalizeAccount(object? value)
    {
        string? text=value switch {
            string s=>s.Trim(),
            double n when double.IsFinite(n) && n>=0 && n<=999999999999999d && Math.Truncate(n)==n => n.ToString("0",Inv),
            int n when n>=0=>n.ToString(Inv),
            _=>null
        };
        if(text is null || !Regex.IsMatch(text,@"^[0-9][0-9 \-]{4,29}[0-9]$")) return null;
        var digits=text.Replace(" ","").Replace("-","");
        return digits.Length is >=6 and <=18 ? digits : null;
    }
    public static string AccountIdentity(Guid organization,string reference)=>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(
            "bank-account-v1|"+organization.ToString("N")+"|skandia|"+reference)));
    public static BankWorkbookResult ParseRows(string sheet,IReadOnlyList<object?[]> rows,DateOnly today)
    {
        var template=Templates.SingleOrDefault(t=>t.Sheet==sheet && rows.Count>t.HeaderRow &&
            t.Header.Select((h,i)=>Text(Cell(rows[t.HeaderRow],i),h)).All(x=>x) &&
            rows[t.HeaderRow].Skip(t.Header.Length).All(Blank));
        if(template is null) return Invalid(sheet.Equals("Kontoutdrag",StringComparison.OrdinalIgnoreCase),"unsupported_bank_format");
        // Metadata contract is specific to the approved Skandia template.
        if(!Text(Cell(rows[0],0),"Kontonummer") || Blank(Cell(rows[0],1)) ||
           !Text(Cell(rows[1],0),"Period") || Cell(rows[1],1) is not string period ||
           !rows[2].All(Blank)) return Invalid(true,"invalid_bank_period");
        var parts=period.Split(" - ",StringSplitOptions.None);
        if(parts.Length!=2 || !TryDate(parts[0],out var start)||!TryDate(parts[1],out var end))
            return Invalid(true,"invalid_bank_period");
        var csv=new StringBuilder("date;description;amount\n");
        decimal? previousBalance=null; decimal previousAmount=0; DateOnly? previousDate=null;
        int count=0; bool blankSeen=false;
        foreach(var row in rows.Skip(template.HeaderRow+1))
        {
            if(row.All(Blank)){blankSeen=true;continue;}
            if(blankSeen || row.Skip(template.Header.Length).Any(v=>!Blank(v)) ||
               !TryDate(Cell(row,template.DateColumn),out var date) ||
               Cell(row,template.DescriptionColumn) is not string description ||
               !TryMoney(Cell(row,template.AmountColumn),out var amount) ||
               !TryMoney(Cell(row,template.BalanceColumn),out var balance) ||
               ++count>BankCsvImport.MaxRows)
                return Invalid(true,"invalid_bank_row");
            if(previousDate.HasValue && (template.Descending ? date>previousDate.Value : date<previousDate.Value))
                return Invalid(true,"invalid_bank_order");
            if(previousBalance.HasValue && (template.Descending ?
               previousBalance.Value!=balance+previousAmount : balance!=previousBalance.Value+amount))
                return Invalid(true,"bank_balance_mismatch");
            previousBalance=balance;previousAmount=amount;previousDate=date;
            csv.Append(date.ToString("yyyy-MM-dd",Inv)).Append(';').Append('"')
                .Append(description.Replace("\"","\"\"")).Append('"').Append(';')
                .Append(amount.ToString("0.00",Inv)).Append('\n');
        }
        var parsed=BankCsvImport.Parse(csv.ToString(),start,end,today);
        if(parsed.Error is not null || parsed.Rows.Count!=count) return Invalid(true,parsed.Error??"invalid_bank_row");
        return new(true,template.Id,start,end,csv.ToString(),count,null,NormalizeAccount(Cell(rows[0],1)));
    }
}
