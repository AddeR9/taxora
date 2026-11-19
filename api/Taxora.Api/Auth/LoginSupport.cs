using System.Net.Mail;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Taxora.Api.Data;

namespace Taxora.Api.Auth;

public sealed class OtpHasher(string secret)
{
    private readonly byte[] _key = Encoding.UTF8.GetBytes(secret);

    public string Hash(string normalizedEmail, string code, Guid challengeId)
    {
        var text = $"{normalizedEmail}:{challengeId:N}:{code}";
        return Convert.ToHexString(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(text)));
    }

    public bool IsValid(string actualHash, string normalizedEmail, string code, Guid challengeId)
    {
        if (actualHash.Length != 64) return false;
        try
        {
            var expected = Convert.FromHexString(actualHash);
            var candidate = Convert.FromHexString(Hash(normalizedEmail, code, challengeId));
            return CryptographicOperations.FixedTimeEquals(expected, candidate);
        }
        catch (FormatException) { return false; }
    }
}

public static class LoginSupport
{
    public static string? NormalizeEmail(string? input)
    {
        if (string.IsNullOrWhiteSpace(input) || input.Length > 254) return null;
        var email = input.Trim();
        if (email.Contains(' ') || email.Contains('\n') || email.Contains('\r')) return null;
        try
        {
            var parsed = new MailAddress(email);
            if (!string.Equals(parsed.Address, email, StringComparison.Ordinal)) return null;
            return email.ToLowerInvariant();
        }
        catch { return null; }
    }

    public static ClaimsPrincipal PrincipalFor(TaxoraUser user)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Email, user.Email),
            new Claim(ClaimTypes.Name, user.Email),
        };
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "TaxoraCookie"));
    }
}

public sealed record EmailStartRequest(string Email);
public sealed record EmailVerifyRequest(string Email, string Code);
