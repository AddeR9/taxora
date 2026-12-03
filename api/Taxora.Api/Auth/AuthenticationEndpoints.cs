using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Admin;
using Taxora.Api.Composition;
using Taxora.Api.Data;
using Taxora.Api.Email;
using static Taxora.Api.Composition.AuthenticationRegistration;

namespace Taxora.Api.Auth;

internal static class AuthenticationEndpoints
{
    internal static void MapAuthenticationEndpoints(this WebApplication app, RuntimeSettings settings)
    {
        var googleEnabled = settings.GoogleEnabled;
        app.MapGet("/api/auth/config", () => Results.Ok(new { googleEnabled, emailEnabled = true }));
        app.MapGet("/api/auth/csrf", (HttpContext http, IAntiforgery antiforgery) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var tokens = antiforgery.GetAndStoreTokens(http);
            return Results.Ok(new { token = tokens.RequestToken });
        });
        app.MapGet("/api/auth/me", async (HttpContext http, TaxoraDb db) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
                return Results.Ok(new { authenticated = false });
            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId);
            if (user is null) return Results.Ok(new { authenticated = false });
            return Results.Ok(new { authenticated = true, user = new { id = user.Id, email = user.Email, googleLinked = user.GoogleSubject is not null } });
        });
        MapEmailEndpoints(app, settings.EmailHourlyLimit);
        app.MapPost("/api/auth/logout", async (HttpContext http, IAntiforgery antiforgery) =>
        {
            if (!await antiforgery.IsRequestValidAsync(http))
                return Results.BadRequest(new { message = "Sidan behöver uppdateras. Försök igen." });
            await http.SignOutAsync(AdminSession.Scheme);
            await http.SignOutAsync(LocalCookie);
            return Results.Ok(new { ok = true });
        });
        MapGoogleEndpoints(app, settings);
    }

    private static void MapEmailEndpoints(WebApplication app, int emailHourlyLimit)
    {
        app.MapPost("/api/auth/email/start", async (
            EmailStartRequest input, HttpContext http, IAntiforgery antiforgery,
            TaxoraDb db, OtpHasher hasher, ILoginEmailSender sender, CancellationToken ct) =>
        {
            if (!await antiforgery.IsRequestValidAsync(http))
                return Results.BadRequest(new { message = "Sidan behöver uppdateras. Försök igen." });

            var normalized = LoginSupport.NormalizeEmail(input.Email);
            if (normalized is null)
                return Results.BadRequest(new { message = "Ange en giltig e-postadress." });

            var now = DateTimeOffset.UtcNow;
            var recent = await db.EmailLoginCodes.Where(x => x.NormalizedEmail == normalized && x.CreatedAt > now.AddHours(-1))
                .OrderByDescending(x => x.CreatedAt).ToListAsync(ct);
            // Same response for registered and unregistered addresses; never query account existence here.
            var nextAllowed = now;
            if (recent.Count > 0 && recent[0].CreatedAt.AddSeconds(60) > nextAllowed)
                nextAllowed = recent[0].CreatedAt.AddSeconds(60);
            if (recent.Count >= emailHourlyLimit && recent[emailHourlyLimit - 1].CreatedAt.AddHours(1) > nextAllowed)
                nextAllowed = recent[emailHourlyLimit - 1].CreatedAt.AddHours(1);
            http.Response.Headers.CacheControl = "no-store";
            if (nextAllowed > now)
            {
                var retry = Math.Max(1, (int)Math.Ceiling((nextAllowed - now).TotalSeconds));
                http.Response.Headers["Retry-After"] = retry.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return Results.Json(new { sent = false, retryAfterSeconds = retry, message = "Ingen ny kod skickades. Du kan använda en tidigare kod om den fortfarande är giltig." }, statusCode: 429);
            }

            // Only the newest challenge should remain valid.
            foreach (var oldCode in recent.Where(x => !x.Consumed)) oldCode.Consumed = true;
            var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
            var challenge = new EmailLoginCode
            {
                NormalizedEmail = normalized,
                CodeHash = "",
                ExpiresAt = now.AddMinutes(10)
            };
            challenge.CodeHash = hasher.Hash(normalized, code, challenge.Id);
            db.EmailLoginCodes.Add(challenge);
            await db.SaveChangesAsync(ct);

            try { await sender.SendCodeAsync(normalized, code, ct); }
            catch (Exception ex)
            {
                app.Logger.LogError(ex, "Could not deliver login email");
                db.EmailLoginCodes.Remove(challenge);
                await db.SaveChangesAsync(ct);
                return Results.Problem("Vi kunde inte skicka koden just nu. Försök igen senare.", statusCode: 503);
            }
            return Results.Ok(new { ok = true, sent = true, retryAfterSeconds = 60, message = "Koden har skickats för leverans." });
        }).RequireRateLimiting("email-start");

        app.MapPost("/api/auth/email/verify", async (
            EmailVerifyRequest input, HttpContext http, IAntiforgery antiforgery,
            TaxoraDb db, OtpHasher hasher, CancellationToken ct) =>
        {
            if (!await antiforgery.IsRequestValidAsync(http))
                return Results.BadRequest(new { message = "Sidan behöver uppdateras. Försök igen." });
            var normalized = LoginSupport.NormalizeEmail(input.Email);
            if (normalized is null || input.Code is null || input.Code.Length != 6 || !input.Code.All(char.IsDigit))
                return Results.BadRequest(new { message = "Felaktig eller utgången kod." });

            var challenge = await db.EmailLoginCodes
                .Where(x => x.NormalizedEmail == normalized && !x.Consumed)
                .OrderByDescending(x => x.CreatedAt).FirstOrDefaultAsync(ct);
            if (challenge is null || challenge.ExpiresAt < DateTimeOffset.UtcNow || challenge.FailedAttempts >= 5)
                return Results.BadRequest(new { message = "Felaktig eller utgången kod. Begär en ny kod." });

            if (!hasher.IsValid(challenge.CodeHash, normalized, input.Code, challenge.Id))
            {
                challenge.FailedAttempts++;
                await db.SaveChangesAsync(ct);
                return Results.BadRequest(new { message = "Felaktig eller utgången kod." });
            }

            challenge.Consumed = true;
            var user = await db.Users.FirstOrDefaultAsync(x => x.NormalizedEmail == normalized, ct);
            if (user is null)
            {
                user = new TaxoraUser { Email = input.Email.Trim(), NormalizedEmail = normalized };
                db.Users.Add(user);
            }
            await db.SaveChangesAsync(ct);
            var principal = LoginSupport.PrincipalFor(user);
            if (principal.Identity is ClaimsIdentity emailIdentity)
            {
                emailIdentity.AddClaim(new Claim(AdminSession.LoginNonce, Guid.NewGuid().ToString()));
                emailIdentity.AddClaim(new Claim(AdminSession.LoginAt, DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }
            await http.SignOutAsync(AdminSession.Scheme);
            await http.SignInAsync(LocalCookie, principal,
                new AuthenticationProperties { IsPersistent = true });
            return Results.Ok(new { authenticated = true, user = new { id = user.Id, email = user.Email, googleLinked = user.GoogleSubject is not null } });
        }).RequireRateLimiting("email-verify");
    }

    private static void MapGoogleEndpoints(WebApplication app, RuntimeSettings settings)
    {
        var googleEnabled = settings.GoogleEnabled;
        var frontendBase = settings.FrontendBase;
        app.MapGet("/api/auth/google/start", () =>
            googleEnabled
                ? Results.Challenge(new AuthenticationProperties { RedirectUri = "/api/auth/google/complete" },
                    authenticationSchemes: new[] { GoogleDefaults.AuthenticationScheme })
                : Results.Redirect($"{frontendBase}/?auth=google-unavailable"));

        app.MapGet("/api/auth/google/complete", async (HttpContext http, TaxoraDb db, CancellationToken ct) =>
        {
            var external = await http.AuthenticateAsync(ExternalCookie);
            if (!external.Succeeded || external.Principal is null)
                return Results.Redirect($"{frontendBase}/?auth=google-failed");

            var email = external.Principal.FindFirstValue(ClaimTypes.Email);
            var normalized = LoginSupport.NormalizeEmail(email);
            var googleSubject = external.Principal.FindFirstValue(ClaimTypes.NameIdentifier);
            var verified = external.Principal.HasClaim("taxora:google_email_verified", "true");
            await http.SignOutAsync(ExternalCookie);
            if (!verified || normalized is null || string.IsNullOrEmpty(googleSubject))
                return Results.Redirect($"{frontendBase}/?auth=google-unverified");

            var user = await db.Users.FirstOrDefaultAsync(x => x.GoogleSubject == googleSubject, ct);
            if (user is null)
            {
                // Do NOT automatically merge by email: it requires explicit proof/account linking.
                if (await db.Users.AnyAsync(x => x.NormalizedEmail == normalized, ct))
                    return Results.Redirect($"{frontendBase}/?auth=google-link-required");
                user = new TaxoraUser
                {
                    Email = email!.Trim(),
                    NormalizedEmail = normalized,
                    GoogleSubject = googleSubject
                };
                db.Users.Add(user);
                await db.SaveChangesAsync(ct);
            }
            await http.SignInAsync(LocalCookie, LoginSupport.PrincipalFor(user),
                new AuthenticationProperties { IsPersistent = true });
            return Results.Redirect($"{frontendBase}/portal");
        });


        // A user who first signed in by email can explicitly connect Google later.
        app.MapGet("/api/auth/google/link", (HttpContext http) =>
        {
            if (!googleEnabled) return Results.Redirect($"{frontendBase}/portal?link=unavailable");
            if (http.User.Identity?.IsAuthenticated != true)
                return Results.Redirect($"{frontendBase}/?auth=login-required");
            return Results.Challenge(
                new AuthenticationProperties { RedirectUri = "/api/auth/google/link-complete" },
                authenticationSchemes: new[] { GoogleDefaults.AuthenticationScheme });
        });

        app.MapGet("/api/auth/google/link-complete", async (HttpContext http, TaxoraDb db, CancellationToken ct) =>
        {
            var external = await http.AuthenticateAsync(ExternalCookie);
            await http.SignOutAsync(ExternalCookie);
            if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ||
                !external.Succeeded || external.Principal is null)
                return Results.Redirect($"{frontendBase}/portal?link=expired");

            var normalized = LoginSupport.NormalizeEmail(external.Principal.FindFirstValue(ClaimTypes.Email));
            var googleSubject = external.Principal.FindFirstValue(ClaimTypes.NameIdentifier);
            if (normalized is null || string.IsNullOrWhiteSpace(googleSubject) ||
                !external.Principal.HasClaim("taxora:google_email_verified", "true"))
                return Results.Redirect($"{frontendBase}/portal?link=unverified");

            var user = await db.Users.FindAsync(new object[] { userId }, ct);
            if (user is null || user.NormalizedEmail != normalized ||
                await db.Users.AnyAsync(x => x.GoogleSubject == googleSubject && x.Id != userId, ct))
                return Results.Redirect($"{frontendBase}/portal?link=email-mismatch");

            user.GoogleSubject = googleSubject;
            await db.SaveChangesAsync(ct);
            return Results.Redirect($"{frontendBase}/portal?link=success");
        });
    }
}
