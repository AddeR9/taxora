using System.Text.RegularExpressions;
namespace Taxora.Api.Accounting;
internal static class BankAiPrivacy
{
    internal static string Minimize(string description)
    {
        // Exclude common personal transfers and free-text references entirely.
        if(Regex.IsMatch(description,@"\b(swish|överföring|transfer|privat|meddelande|ocr|iban|personnummer)\b",RegexOptions.IgnoreCase))return "";
        var text=Regex.Replace(description,@"\S+@\S+"," ");
        text=Regex.Replace(text,@"\d"," ");
        text=Regex.Replace(text,@"[^\p{L}\s]"," ");
        return string.Join(" ",text.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries).Take(8));
    }
}
