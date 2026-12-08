using System.Globalization;
using System.Text;

namespace Taxora.Api.Accounting;

// Shared text normalization for curated merchant proposals. A normalized
// merchant name is not a verified legal identity or an accounting decision.
public static class MerchantIdentityPolicy
{
    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var text = value.Normalize(NormalizationForm.FormD);
        var chars = new StringBuilder();
        foreach (var c in text)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            chars.Append(char.IsLetterOrDigit(c) ? char.ToUpperInvariant(c) : ' ');
        }
        var result = string.Join(" ", chars.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        // Strip a structured giro prefix only when followed by a merchant name.
        // The number is not itself proof of a document's bank account.
        result = System.Text.RegularExpressions.Regex.Replace(result,
            @"^(?:BG|BANKGIRO|PG|PLUSGIRO) [0-9]{2,8}(?: [0-9]{1,5})? (?=[A-Z])", "");
        foreach (var prefix in new[] { "KORTKOP ", "KORTBETALNING ", "KORTTRANSAKTION " })
            if (result.StartsWith(prefix, StringComparison.Ordinal)) return result[prefix.Length..];
        return result;
    }

    internal static bool Matches(string name, string alias) =>
        name == alias || name.StartsWith(alias + " ", StringComparison.Ordinal);

    // Only public, explicitly curated identities can be shared as proposals.
    public static string? KnownIdentity(string? value)
    {
        var name = Normalize(value);
        foreach (var (alias, key) in BankMerchantKnowledge.Identities)
            if (Matches(name, alias)) return key;
        return null;
    }

    // Preserve the old matcher's exact-text fallback for unknown merchants.
    // Generic transfer descriptions alone cannot identify a supplier.
    internal static string MatchingKey(string? value)
    {
        var name = Normalize(value);
        var known = KnownIdentity(value);
        if (known is not null) return known;
        return name.Length < 4 || name is "SWISH" or "BANKGIRO" or "PLUSGIRO" or "AUTOGIRO" or
            "BETALNING" or "KORTKOP" or "OVERFORING" or "PAYPAL" or "KLARNA" ? "" : name;
    }
}
