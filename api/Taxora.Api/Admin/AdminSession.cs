using System.Buffers.Binary;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Taxora.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Taxora.Api.Admin;

// Staging only. No live document reads/writes. Provision per-person secrets out of band.
public static class AdminSession
{
    public const string Scheme = "TaxoraAdmin";
    public const string LoginNonce = "taxora:email_login_nonce";
    public const string LoginAt = "taxora:email_login_at";
    public static bool Enabled(IConfiguration config, IWebHostEnvironment env) =>
        config.GetValue<bool>("Admin:EnablePreview") &&
        (env.IsDevelopment() ||
         (string.Equals(config["RAILWAY_ENVIRONMENT_NAME"], "staging", StringComparison.OrdinalIgnoreCase) &&
          !string.IsNullOrWhiteSpace(config["Staging:PreviewPassword"])));

    public static string? ConfiguredRole(IConfiguration config, Guid id)
    {
        var role = config[$"Admin:Accounts:{id:D}:Role"];
        return role is "support" or "superadmin" ? role : null;
    }
    public static async Task<(string Role, byte[] Key)?> AccountAsync(HttpContext http, IConfiguration config, Guid id)
    {
        var role = ConfiguredRole(config, id);
        if (role is null) return null;
        var configured = config[$"Admin:Accounts:{id:D}:TotpSecret"];
        if (!string.IsNullOrEmpty(configured))
        {
            var key = DecodeSecret(configured);
            return key is null ? null : (role, key);
        }
        var db = http.RequestServices.GetRequiredService<TaxoraDb>();
        var encrypted = await db.Database.SqlQuery<string>($"""
            SELECT "ProtectedSecret" AS "Value" FROM "AdminMfaEnrollments" WHERE "UserId" = {id}
            """).SingleOrDefaultAsync(http.RequestAborted);
        if (encrypted is null) return null;
        var protector = http.RequestServices.GetRequiredService<IDataProtectionProvider>().CreateProtector("Taxora.Admin.Totp.v1", id.ToString("D"));
        var stored = DecodeSecret(protector.Unprotect(encrypted));
        return stored is null ? null : (role, stored);
    }
    public static byte[]? DecodeSecret(string? value)
    {
        // Exactly 160 random bits encoded as unpadded RFC4648 Base32.
        if (value is null || value.Length != 32) return null;
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var key = new byte[20]; var bits = 0; var buffer = 0; var index = 0;
        foreach (var ch in value.ToUpperInvariant())
        {
            var n = alphabet.IndexOf(ch);
            if (n < 0) return null;
            buffer = (buffer << 5) | n; bits += 5;
            if (bits >= 8) { bits -= 8; key[index++] = (byte)(buffer >> bits); buffer &= (1 << bits) - 1; }
        }
        return index == 20 ? key : null;
    }
    public static string Code(byte[] key, long step)
    {
        Span<byte> data = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(data, step);
        var digest = HMACSHA1.HashData(key, data);
        var offset = digest[^1] & 15;
        return ((BinaryPrimitives.ReadInt32BigEndian(digest.AsSpan(offset, 4)) & int.MaxValue) % 1_000_000)
            .ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
    }
    private static string Fingerprint(byte[] key) => Convert.ToHexString(SHA256.HashData(key));
    public static bool FreshEmail(ClaimsPrincipal user, DateTimeOffset now) =>
        Guid.TryParse(user.FindFirstValue(LoginNonce), out _) &&
        long.TryParse(user.FindFirstValue(LoginAt), out var seconds) &&
        seconds <= now.ToUnixTimeSeconds() && seconds >= now.AddMinutes(-10).ToUnixTimeSeconds();

    public static async Task<string?> ActiveRole(HttpContext http, Guid actor, IConfiguration config)
    {
        var account = await AccountAsync(http, config, actor);
        if (account is not { } allowed) return null;
        var result = await http.AuthenticateAsync(Scheme);
        var p = result.Principal;
        var nonce = http.User.FindFirstValue(LoginNonce);
        if (!result.Succeeded || p is null || string.IsNullOrEmpty(nonce) ||
            p.FindFirstValue(ClaimTypes.NameIdentifier) != actor.ToString() ||
            p.FindFirstValue(LoginNonce) != nonce || p.FindFirstValue(ClaimTypes.Role) != allowed.Role ||
            p.FindFirstValue("taxora:admin_key") != Fingerprint(allowed.Key)) return null;
        return allowed.Role;
    }

    public static void MapAdminSession(this WebApplication app)
    {
        var group = app.MapGroup("/api/admin/session");
        group.AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            http.Response.Headers.CacheControl = "no-store";
            if (!Enabled(app.Configuration, app.Environment)) return Results.NotFound();
            if (http.User.Identity?.IsAuthenticated != true ||
                !Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out _)) return Results.Unauthorized();
            return await next(ctx);
        });
        group.MapGet("", async (HttpContext http) =>
        {
            var actor = Guid.Parse(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var account = await AccountAsync(http, app.Configuration, actor);
            var role = await ActiveRole(http, actor, app.Configuration);
            var now = DateTimeOffset.UtcNow;
            var enrollmentStatus = account.HasValue ? "enrolled" : AdminEnrollment.InvitationStatus(app.Configuration, actor, now);
            return Results.Ok(new { eligible = account.HasValue, role, freshEmail = FreshEmail(http.User, now),
                enrollmentAvailable = enrollmentStatus == "ready", enrollmentStatus });
        });
        AdminEnrollment.Map(group, app);
        group.MapPost("", async (AdminCode input, HttpContext http, IAntiforgery csrf, AdminMfaGuard guard, TaxoraDb db, CancellationToken ct) =>
        {
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest();
            var actor = Guid.Parse(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var account = await AccountAsync(http, app.Configuration, actor);
            var now = DateTimeOffset.UtcNow;
            if (account is not { } allowed || !FreshEmail(http.User, now)) return Results.StatusCode(403);
            if (!await db.Users.AsNoTracking().AnyAsync(u => u.Id == actor, ct)) return Results.Unauthorized();
            var outcome = guard.Verify(actor, allowed.Key, input.Code, now);
            if (outcome == "limited") return Results.StatusCode(429);
            if (outcome != "ok") { app.Logger.LogWarning("Admin MFA denied: actor={ActorId}", actor); return Results.BadRequest(new { message = "Ogiltig eller redan använd kod." }); }
            await IssueAsync(http, actor, allowed.Role, allowed.Key, now);
            return Results.Ok(new { role = allowed.Role });
        }).RequireRateLimiting("admin-mfa");
    }
    internal static async Task IssueAsync(HttpContext http, Guid actor, string role, byte[] key, DateTimeOffset now)
    {
        var identity = new ClaimsIdentity(new[] {
            new Claim(ClaimTypes.NameIdentifier, actor.ToString()),
            new Claim(ClaimTypes.Role, role),
            new Claim(LoginNonce, http.User.FindFirstValue(LoginNonce)!),
            new Claim("taxora:admin_key", Fingerprint(key))
        }, Scheme);
        await http.SignInAsync(Scheme, new ClaimsPrincipal(identity), new AuthenticationProperties
        { IsPersistent = false, AllowRefresh = false, ExpiresUtc = now.AddMinutes(20) });
        http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Taxora.Admin.Access").LogInformation("Admin MFA accepted: actor={ActorId}, role={Role}", actor, role);
    }
    public sealed record AdminCode(string? Code);
}

// Single-instance preview only; restart clears this state. Durable replay prevention,
// centralized throttling, and security review are mandatory before production.
public sealed class AdminMfaGuard
{
    private readonly object gate = new();
    private readonly Dictionary<Guid, (long Step, long Window, int Attempts)> state = new();
    public string Verify(Guid actor, byte[] key, string? code, DateTimeOffset now)
    {
        lock (gate)
        {
            var step = now.ToUnixTimeSeconds() / 30;
            var window = now.ToUnixTimeSeconds() / 300;
            var old = state.GetValueOrDefault(actor, (Step: -1L, Window: -1L, Attempts: 0));
            var attempts = old.Window == window ? old.Attempts : 0;
            if (attempts >= 5) return "limited";
            state[actor] = (old.Step, window, attempts + 1);
            if (code is null || code.Length != 6 || code.Any(c => c is < '0' or > '9')) return "invalid";
            for (var candidate = step - 1; candidate <= step + 1; candidate++)
            {
                if (candidate <= old.Step) continue;
                if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(code), Encoding.ASCII.GetBytes(AdminSession.Code(key, candidate)))) continue;
                state[actor] = (candidate, window, attempts + 1);
                return "ok";
            }
            return "invalid";
        }
    }
}
