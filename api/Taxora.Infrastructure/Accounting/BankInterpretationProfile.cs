using System.Globalization;
using System.Text.RegularExpressions;

namespace Taxora.Api.Accounting;

// AI receives only safe structural features, never original cell values.
// The same date-format vocabulary is used by suggestions and validation.
public static class BankInterpretationProfile
{
    public static IReadOnlyList<string> DateFormats {get;}=Array.AsReadOnly(new[]{"yyyy-MM-dd","yyyyMMdd","dd.MM.yyyy","dd/MM/yyyy","dd-MM-yyyy","yyyy/MM/dd"});
    public sealed record ColumnShape(int Index,string Label,string[] DateFormats,string[] DecimalMarks,bool HasEmptyValues,bool HasNegativeValues);
    public static ColumnShape[] Describe(BankTable table,Func<string,string> safeLabel)
    {
        return table.Headers.Select((h,i)=>{
            var values=table.Rows.Select(r=>r[i].Trim()).Where(v=>v.Length>0).ToArray();
            var dates=values.Length==0?Array.Empty<string>():DateFormats.Where(f=>values.All(v=>DateOnly.TryParseExact(v,f,CultureInfo.InvariantCulture,DateTimeStyles.None,out _))).ToArray();
            var marks=values.Length==0?Array.Empty<string>():new[]{".",","}.Where(m=>values.All(v=>Regex.IsMatch(v,@"^[+-]?[0-9]+(?:"+Regex.Escape(m)+@"[0-9]{1,2})?$",RegexOptions.CultureInvariant))).ToArray();
            return new ColumnShape(i,safeLabel(h),dates,marks,values.Length!=table.Rows.Length,values.Any(v=>v.StartsWith("-",StringComparison.Ordinal)));
        }).ToArray();
    }
}
