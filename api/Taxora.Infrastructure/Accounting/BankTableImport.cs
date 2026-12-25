using System.Globalization;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Text;

namespace Taxora.Api.Accounting;

// Deliberately narrow configurable table format. No source or account identity
// follows from matching a column structure. Never execute expressions/macros.
public sealed record BankTable(string Signature,string[] Headers,string[][] Rows,string Layout,
    IReadOnlyDictionary<string,string>? Metadata=null);
public sealed record BankTableMapping(int Date,int Description,int Amount,int? Balance,string DateFormat,string DecimalMark,
    int? Source=null,int? Account=null,int? Currency=null,int? Debit=null,int? Credit=null,bool DebitNegative=false,bool InvertAmount=false);
public sealed record BankTableRead(BankTable? Table,string? Error);
public sealed record BankLayoutOption(string Signature,string Layout,string[] Headers,int RowCount);
public sealed record BankRawInspection(string Encoding,string[] Lines,bool Truncated);
public sealed record BankTableProjection(string? Csv,DateOnly? Start,DateOnly? End,int Count,string? Error,int? FailedRow=null,string? FailedField=null);
public static class BankTableImport
{
    private static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
    public static BankRawInspection? InspectRaw(byte[] bytes,string extension)=>BankDocumentReader.InspectRaw(bytes,extension);
    public static BankTableRead Read(byte[] bytes,string extension)=>BankDocumentReader.Read(bytes,extension);
    public static BankTable[] Candidates(byte[] bytes,string extension)=>BankDocumentReader.Candidates(bytes,extension);
    public static BankTable? Select(byte[] bytes,string extension,string? signature)=>BankDocumentReader.Select(bytes,extension,signature);
    public static bool IsCsvText(byte[] bytes)=>BankDocumentReader.IsCsvText(bytes);
    // Display-only clues; neither filename nor bank name is proof of ownership.
    public static string? BankHint(string fileName,BankTable? table)
    {
        var known=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Nordea"]="Nordea",["Swedbank"]="Swedbank",["Skandia"]="Skandiabanken",
            ["Skandiabanken"]="Skandiabanken",["SEB"]="SEB",["Handelsbanken"]="Handelsbanken",
            ["Danske Bank"]="Danske Bank",["Länsförsäkringar"]="Länsförsäkringar Bank",
            ["Länsförsäkringar Bank"]="Länsförsäkringar Bank"
        };
        foreach(var institute in SwedishClearingRegistry.Institutes())known.TryAdd(institute,institute);
        var hints=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var clearingBank=SwedishClearingRegistry.FromFileName(fileName);
        if(clearingBank is not null)hints.Add(clearingBank);
        foreach(var bank in known)
            if(Regex.IsMatch(fileName,@"(?<![\p{L}\p{N}])"+Regex.Escape(bank.Key)+@"(?![\p{L}\p{N}])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))
                hints.Add(bank.Value);
        if(Regex.IsMatch(fileName,@"^personkonto(?:\s|_|-)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))
            hints.Add("Nordea");
        if(table is not null)
        {
            if(table.Metadata?.GetValueOrDefault("clearing") is { } metaClearing)
            {
                if(SwedishClearingRegistry.Find(metaClearing) is not { } metaInstitute)return null;
                hints.Add(metaInstitute);
            }
            if(table.Metadata?.GetValueOrDefault("bank") is { } metaBank)
            {
                if(!known.TryGetValue(metaBank,out var bank))return null;
                hints.Add(bank);
            }
            var source=Array.FindIndex(table.Headers,h=>h is "bank" or "banknamn" or "bank name");
            if(source>=0)
            {
                var values=table.Rows.Select(r=>r[source].Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                if(values.Length!=1)return null;
                if(!known.TryGetValue(values[0],out var bank))return null;
                hints.Add(bank);
            }
            var clearing=Array.FindIndex(table.Headers,h=>h is "clearingnummer" or "clearing number" or "clearing");
            if(clearing>=0)
            {
                var values=table.Rows.Select(r=>r[clearing].Trim()).Distinct(StringComparer.Ordinal).ToArray();
                if(values.Length!=1)return null;
                var institute=SwedishClearingRegistry.Find(values[0]);
                if(institute is null)return null;
                hints.Add(institute);
            }
        }
        return hints.Count==1?hints.Single():null;
    }

    public static BankTableMapping? Suggest(BankTable table)
    {
        int Find(params string[] labels)
        {
            var matches=table.Headers.Select((h,i)=>(h,i)).Where(x=>labels.Contains(x.h,StringComparer.Ordinal)).ToArray();
            return matches.Length==1?matches[0].i:-1;
        }
        var date=Find("date","datum","bokföringsdag","bokföringsdatum","booking date");
        var description=Find("description","text","beskrivning","transaktionstext","rubrik");
        var amount=Find("amount","belopp");
        var balance=Find("saldo","balance","bokfört saldo");
        if(date<0||description<0||amount<0)return null;
        var source=Find("bank","banknamn","bank name");
        var account=Find("kontonummer","account number","account");
        var currency=Find("valuta","currency");
        var dateFormat=BankInterpretationProfile.DateFormats.FirstOrDefault(f=>table.Rows.All(r=>DateOnly.TryParseExact(r[date].Trim(),f,Invariant,DateTimeStyles.None,out _)))??"yyyy-MM-dd";
        var m=new BankTableMapping(date,description,amount,balance<0?null:balance,dateFormat,
            table.Rows.Any(row=>row[amount].Contains(','))?",":".",source<0?null:source,account<0?null:account,currency<0?null:currency);
        return m;
    }
    // Explicit, constant CSV source/account/currency columns, or a text "Clearingnummer:" /
    // "Kontonummer:" / "Valuta: SEK" header block above the table. No filename, suffix or row amounts.
    // Numeric Excel cells may lose account leading zeroes, so only text metadata is used for Excel.
    public static string? VerifiedIdentityKey(BankTable table,BankTableMapping mapping,Guid org)
    {
        if(org!=Guid.Empty&&table.Rows.Length>0&&mapping.Source is null&&mapping.Account is null&&mapping.Currency is null&&
           table.Metadata is { } meta&&meta.GetValueOrDefault("currency")=="SEK"&&
           meta.GetValueOrDefault("clearing") is { } clearingText&&meta.GetValueOrDefault("account") is { } accountText)
        {
            var clearing=clearingText.Replace("-","").Replace(" ","");
            var institute=SwedishClearingRegistry.Find(clearing);
            var number=BankWorkbookImport.NormalizeAccount(accountText);
            if(institute is null||number is null||!Regex.IsMatch(clearing,@"^[0-9]{4,5}$"))return null;
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                "bank-intake-binding-v2|"+org.ToString("N")+"|"+table.Signature+"|"+institute+"|"+clearing+"|"+number)));
        }
        if(org==Guid.Empty||!table.Layout.StartsWith("csv:",StringComparison.Ordinal)||
           mapping.Source is not int source||mapping.Account is not int account||mapping.Currency is not int currency||
           new[]{source,account,currency}.Distinct().Count()!=3||
           new[]{source,account,currency}.Any(i=>i<0||i>=table.Headers.Length)||table.Rows.Length==0)return null;
        var bank=table.Rows[0][source].Trim().Normalize(NormalizationForm.FormKC).ToLowerInvariant();
        var reference=BankWorkbookImport.NormalizeAccount(table.Rows[0][account]);
        if(bank.Length is <2 or >80||!Regex.IsMatch(bank,@"^[\p{L}][\p{L} .&-]+$")||reference is null)return null;
        if(table.Rows.Any(r=>r[source].Trim().Normalize(NormalizationForm.FormKC).ToLowerInvariant()!=bank||
            BankWorkbookImport.NormalizeAccount(r[account])!=reference||r[currency].Trim()!="SEK"))return null;
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("bank-intake-binding-v1|"+org.ToString("N")+"|"+table.Signature+"|"+bank+"|"+reference)));
    }
    public static BankTableProjection Project(BankTable table,BankTableMapping? mapping,DateOnly today)
    {
        static BankTableProjection Fail(string code,int? row=null,string? field=null)=>new(null,null,null,0,code,row,field);
        if(mapping is null || !BankInterpretationProfile.DateFormats.Contains(mapping.DateFormat) ||
            mapping.DecimalMark is not ("." or ","))return Fail("invalid_mapping");
        var split=mapping.Debit.HasValue||mapping.Credit.HasValue;
        if(split&&(mapping.Debit is null||mapping.Credit is null||mapping.Amount!=-1||mapping.InvertAmount)||
            !split&&(mapping.Amount<0||mapping.DebitNegative))return Fail("invalid_mapping");
        var columns=new[]{mapping.Date,mapping.Description}.Concat(split?new[]{mapping.Debit!.Value,mapping.Credit!.Value}:new[]{mapping.Amount}).Concat(
            new[]{mapping.Balance,mapping.Source,mapping.Account,mapping.Currency}.Where(x=>x.HasValue).Select(x=>x!.Value)).ToArray();
        if(columns.Any(i=>i<0||i>=table.Headers.Length)||columns.Distinct().Count()!=columns.Length)return Fail("invalid_mapping");
        if(mapping.Currency is int currencyColumn && table.Rows.Any(row=>!string.Equals(row[currencyColumn].Trim(),"SEK",StringComparison.Ordinal)))
            return Fail("currency_mismatch");
        var culture=(CultureInfo)Invariant.Clone();
        culture.NumberFormat.NumberDecimalSeparator=mapping.DecimalMark;
        bool Money(string s,out decimal value)=>decimal.TryParse(s.Trim(),NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,culture,out value)
            && value>=-9999999999.99m && value<=9999999999.99m && decimal.Round(value,2)==value;
        var rows=new List<(DateOnly Date,string Description,decimal Amount,decimal? Balance)>();
        foreach(var row in table.Rows)
        {
            var rowNumber=rows.Count+1;
            if(!DateOnly.TryParseExact(row[mapping.Date].Trim(),mapping.DateFormat,Invariant,DateTimeStyles.None,out var date)||
                date.Year<2000||date>today)return Fail("invalid_row",rowNumber,"date");
            if(string.IsNullOrWhiteSpace(row[mapping.Description])||row[mapping.Description].Length>500)
                return Fail("invalid_row",rowNumber,"description");
            decimal amount;
            if(split)
            {
                bool Component(string value,out decimal n)
                {if(string.IsNullOrWhiteSpace(value)){n=0;return true;}return Money(value,out n);}
                if(!Component(row[mapping.Debit!.Value],out var debit)||!Component(row[mapping.Credit!.Value],out var credit)||
                    credit<0||(mapping.DebitNegative?debit>0:debit<0)||(debit!=0&&credit!=0)||(debit==0&&credit==0))
                    return Fail("invalid_row",rowNumber,"debit_credit");
                amount=credit-Math.Abs(debit);
            }
            else
            {
                if(!Money(row[mapping.Amount],out amount)||amount==0)return Fail("invalid_row",rowNumber,"amount");
                if(mapping.InvertAmount)amount=-amount;
            }
            decimal? balance=null;
            if(mapping.Balance is int bi)
            {
                if(!Money(row[bi],out var v))return Fail("invalid_balance",rowNumber,"balance");
                balance=v;
            }
            rows.Add((date,row[mapping.Description],amount,balance));
        }
        if(rows.Count==0)return Fail("empty_table");
        var start=rows.Min(x=>x.Date);var end=rows.Max(x=>x.Date);
        if(mapping.Balance is not null)
        {
            var asc=true;var desc=true;
            for(var i=1;i<rows.Count;i++)
            {
                var a=rows[i-1];var b=rows[i];
                asc &= a.Date<=b.Date && a.Balance+b.Amount==b.Balance;
                desc &= a.Date>=b.Date && b.Balance+a.Amount==a.Balance;
            }
            if(!asc&&!desc)return Fail("balance_mismatch");
        }
        var csv=new StringBuilder("date;description;amount\n");
        foreach(var row in rows)
            csv.Append(row.Date.ToString("yyyy-MM-dd",Invariant)).Append(';').Append('"')
                .Append(row.Description.Replace("\"","\"\"")).Append('"').Append(';')
                .Append(row.Amount.ToString("0.00",Invariant)).Append('\n');
        var canonical=BankCsvImport.Parse(csv.ToString(),start,end,today);
        if(canonical.Error is not null||canonical.Rows.Count!=rows.Count)return Fail(canonical.Error??"row_count");
        return new(csv.ToString(),start,end,rows.Count,null);
    }
}
