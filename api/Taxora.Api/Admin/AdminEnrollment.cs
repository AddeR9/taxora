using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;

namespace Taxora.Api.Admin;

// An operator explicitly authorizes one UUID and supplies a short-lived high-entropy
// invitation via a separate trusted channel. An email-only session cannot enroll.
public static class AdminEnrollment
{
    // Only the authenticated account's own status; never return token, expiry value or key.
    internal static string InvitationStatus(IConfiguration config, Guid actor, DateTimeOffset now)
    {
        if (AdminSession.ConfiguredRole(config, actor) is null) return "not_assigned";
        var prefix = $"Admin:Accounts:{actor:D}:";
        if (!string.IsNullOrEmpty(config[prefix + "TotpSecret"])) return "invalid_configured_key";
        var token = config[prefix + "EnrollmentToken"];
        if (string.IsNullOrEmpty(token)) return "invitation_missing";
        if (token.Length is < 32 or > 128) return "invalid_token_length";
        if (!DateTimeOffset.TryParse(config[prefix + "EnrollmentExpiresUtc"], System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var expires)) return "invalid_expiry";
        if (expires <= now) return "expired";
        if (expires > now.AddHours(24)) return "expiry_too_far";
        return "ready";
    }
    internal static string? Invite(IConfiguration config, Guid actor, DateTimeOffset now) =>
        InvitationStatus(config, actor, now) == "ready" ? config[$"Admin:Accounts:{actor:D}:EnrollmentToken"] : null;
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static bool Equal(string a, string b) => CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(a)), SHA256.HashData(Encoding.UTF8.GetBytes(b)));
    private static string NewSecret()
    {
        // Each of the 32 characters is independently uniform over 32 possibilities.
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        return new string(Enumerable.Range(0, 32).Select(_ => alphabet[RandomNumberGenerator.GetInt32(32)]).ToArray());
    }
    private static IDataProtector TicketProtector(IDataProtectionProvider provider, Guid actor) => provider.CreateProtector("Taxora.Admin.Enrollment.v1", actor.ToString("D"));
    public static void Map(RouteGroupBuilder group, WebApplication app)
    {
        group.MapPost("/enroll/start", async (StartInput input, HttpContext http, IAntiforgery csrf, IDataProtectionProvider protection) =>
        {
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest();
            var actor = Guid.Parse(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var now = DateTimeOffset.UtcNow;
            var invite = Invite(app.Configuration, actor, now);
            if (!AdminSession.FreshEmail(http.User, now) || invite is null ||
                input.Token is null || input.Token.Length > 128 || !Equal(invite, input.Token) ||
                await AdminSession.AccountAsync(http, app.Configuration, actor) is not null) return Results.StatusCode(403);
            var secret = NewSecret();
            var ticket = TicketProtector(protection, actor).Protect(JsonSerializer.Serialize(new Pending(
                actor, http.User.FindFirstValue(AdminSession.LoginNonce)!, Hash(invite), secret, now.AddMinutes(5))));
            return Results.Ok(new { secret, ticket });
        }).RequireRateLimiting("admin-mfa");
        group.MapPost("/enroll/confirm", async (ConfirmInput input, HttpContext http, IAntiforgery csrf, IDataProtectionProvider protection,
            AdminMfaGuard guard, TaxoraDb db, CancellationToken ct) =>
        {
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest();
            var actor = Guid.Parse(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var now = DateTimeOffset.UtcNow;
            var invite = Invite(app.Configuration, actor, now);
            var role = AdminSession.ConfiguredRole(app.Configuration, actor);
            if (!AdminSession.FreshEmail(http.User, now) || invite is null || role is null ||
                await AdminSession.AccountAsync(http, app.Configuration, actor) is not null) return Results.StatusCode(403);
            if (string.IsNullOrEmpty(input.Ticket) || input.Ticket.Length > 4096) return Results.BadRequest();
            Pending? pending;
            try { pending = JsonSerializer.Deserialize<Pending>(TicketProtector(protection, actor).Unprotect(input.Ticket)); }
            catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException) { return Results.BadRequest(); }
            if (pending is null || pending.Actor != actor || pending.Expires <= now ||
                pending.Nonce != http.User.FindFirstValue(AdminSession.LoginNonce) || !Equal(pending.InviteHash, Hash(invite))) return Results.BadRequest();
            var key = AdminSession.DecodeSecret(pending.Secret);
            if (key is null) return Results.BadRequest();
            var outcome = guard.Verify(actor, key, input.Code, now);
            if (outcome == "limited") return Results.StatusCode(429);
            if (outcome != "ok") return Results.BadRequest(new { message = "Ogiltig kod." });
            var encrypted = protection.CreateProtector("Taxora.Admin.Totp.v1", actor.ToString("D")).Protect(pending.Secret);
            var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "AdminMfaEnrollments" ("UserId", "ProtectedSecret", "EnrolledAt")
                VALUES ({actor}, {encrypted}, {now}) ON CONFLICT ("UserId") DO NOTHING
                """, ct);
            if (inserted != 1) return Results.Conflict();
            await AdminSession.IssueAsync(http, actor, role, key, now);
            app.Logger.LogInformation("Admin MFA enrolled: actor={ActorId}", actor);
            return Results.Ok(new { role });
        }).RequireRateLimiting("admin-mfa");
    }
    public sealed record StartInput(string? Token);
    public sealed record ConfirmInput(string? Ticket, string? Code);
    public sealed record Pending(Guid Actor, string Nonce, string InviteHash, string Secret, DateTimeOffset Expires);
}
