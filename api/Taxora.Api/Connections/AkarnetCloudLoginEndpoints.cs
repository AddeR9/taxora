using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;

namespace Taxora.Api.Connections;

/// <summary>
/// Privileged issuance and atomic redemption for future Åkarnet browser broker.
/// Not a live login implementation: feature flag OFF by default.
/// API never receives Åkarnet passwords/cookies; worker must verify the real
/// authenticated Åkarnet header before storing any session state.
/// </summary>
public static class AkarnetCloudLoginEndpoints
{
    public static void MapAkarnetCloudLoginEndpoints(this WebApplication app)
    {
        var routes = app.MapGroup("/api/account/akarnet/cloud-login");

        // The feature is intentionally disabled until the isolated browser broker,
        // encrypted vault and authenticated TLS transport are deployed and reviewed.
        static bool Enabled(IConfiguration cfg) =>
            string.Equals(cfg["AkarnetCloud:EnableLoginGrants"], "true",
                StringComparison.OrdinalIgnoreCase) &&
            Encoding.UTF8.GetByteCount(cfg["AkarnetCloud:WorkerSecret"] ?? "") >= 32;

        routes.MapPost("/start", async (HttpContext http, IAntiforgery antiforgery,
            TaxoraDb db, IConfiguration cfg, AkarnetCloudBrowserClient browser,
            BrowserStartRequest input, CancellationToken ct) =>
        {
            if (!Enabled(cfg)) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            if (!await antiforgery.IsRequestValidAsync(http))
                return Results.BadRequest(new { message = "Uppdatera sidan och försök igen." });
            if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
                return Results.Unauthorized();

            // Do NOT provision a taxi company here. Agency-only users have no
            // entitlement to start an Åkarnet browser, even if authenticated.
            var memberships = await db.OrganizationMembers.AsNoTracking()
                .Where(x => x.UserId == userId)
                .Select(x => new { x.OrganizationId, x.Role }).Take(2).ToListAsync(ct);
            if (memberships.Count != 1 ||
                memberships[0].Role is not ("owner" or "admin"))
                return Results.Forbid();
            var orgId = memberships[0].OrganizationId;
            var provider = await db.Organizations.AsNoTracking()
                .Where(x => x.Id == orgId)
                .Select(x => x.SelectedReportingCenterId).FirstOrDefaultAsync(ct);
            if (!string.Equals(provider, "akarnet", StringComparison.OrdinalIgnoreCase))
                return Results.Conflict(new { message = "Välj Åkarnet som redovisningscentral först." });

            var now = DateTimeOffset.UtcNow;
            await db.AkarnetLoginGrants
                .Where(x => x.OrganizationId == orgId && x.Status == "pending")
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(x => x.Status, "revoked"), ct);
            // Every new grant revokes older pending grants for this company.
            var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');
            var tokenHash = Convert.ToHexString(SHA256.HashData(
                Encoding.ASCII.GetBytes(token))).ToLowerInvariant();
            var grant = new AkarnetLoginGrant {
                OrganizationId = orgId, UserId = userId, TokenHash = tokenHash,
                IssuedAt = now, ExpiresAt = now.AddMinutes(5)
            };
            db.AkarnetLoginGrants.Add(grant);
            await db.SaveChangesAsync(ct);
            string? sessionId = null;
            var browserBusy = false;
            try { sessionId = await browser.StartAsync(grant.Id, orgId, userId, token,
                input.Device == "mobile" ? "mobile" : "desktop", input.Width, input.Height, ct); }
            catch (InvalidOperationException e) when (e.Message == "browser_busy") { browserBusy = true; }
            catch (Exception) { /* Private worker may be offline; never echo credentials. */ }
            if (sessionId is null)
            {
                await db.AkarnetLoginGrants.Where(x => x.Id == grant.Id &&
                    x.Status == "pending")
                    .ExecuteUpdateAsync(update => update.SetProperty(x => x.Status, "revoked"), ct);
                if (browserBusy) return Results.Conflict(new { message = "En Åkarnet-inloggning pågår redan. Försök igen om en stund." });
                return Results.Json(new { message = "Åkarnets webbläsare kunde inte startas. Försök igen." },
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new { sessionId, expiresAt = now.AddMinutes(10),
                status = "awaiting_login" });
        }).RequireAuthorization().RequireRateLimiting("bridge-start");

        // Internal broker redemption. This route is NOT cookie authenticated:
        // the broker authenticates with a distinct server-managed secret over TLS
        // or Railway private networking, and the short-lived grant token is also
        // required. No public browser should know WorkerSecret.
        routes.MapPost("/redeem", async (HttpContext http, IConfiguration cfg,
            TaxoraDb db, RedeemAkarnetGrant input, CancellationToken ct) =>
        {
            if (!Enabled(cfg)) return Results.NotFound();
            var configured = cfg["AkarnetCloud:WorkerSecret"]!;
            var presented = http.Request.Headers["X-Taxora-Worker-Key"].ToString();
            if (!SafeEquals(configured, presented)) return Results.Unauthorized();
            if (input is null || input.GrantId == Guid.Empty ||
                input.OrganizationId == Guid.Empty || input.UserId == Guid.Empty ||
                !IsToken(input.Token)) return Results.BadRequest();

            var tokenHash = Convert.ToHexString(SHA256.HashData(
                Encoding.ASCII.GetBytes(input.Token!))).ToLowerInvariant();
            var now = DateTimeOffset.UtcNow;

            // Single atomic UPDATE across Railway API replicas: only one
            // browser worker can claim a grant, and org admin rights are checked
            // at the point of redemption, not only when the grant was created.
            var claimed = await db.AkarnetLoginGrants
                .Where(x => x.Id == input.GrantId &&
                    x.OrganizationId == input.OrganizationId &&
                    x.UserId == input.UserId && x.TokenHash == tokenHash &&
                    x.Status == "pending" && x.ExpiresAt > now &&
                    db.OrganizationMembers.Any(m => m.OrganizationId == x.OrganizationId &&
                        m.UserId == x.UserId && (m.Role == "owner" || m.Role == "admin")))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(x => x.Status, "consumed")
                    .SetProperty(x => x.ConsumedAt, (DateTimeOffset?)now), ct);

            return claimed == 1
                ? Results.Ok(new { authorized = true })
                : Results.Unauthorized();
        });

        routes.MapPost("/revoke", async (HttpContext http, IAntiforgery antiforgery,
            IConfiguration cfg, TaxoraDb db, CancellationToken ct) =>
        {
            if (!Enabled(cfg)) return Results.NotFound();
            if (!await antiforgery.IsRequestValidAsync(http))
                return Results.BadRequest();
            if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
                return Results.Unauthorized();
            await db.AkarnetLoginGrants
                .Where(x => x.UserId == userId && x.Status == "pending")
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.Status, "revoked"), ct);
            return Results.Ok(new { revoked = true });
        }).RequireAuthorization();
    }

    private static bool IsToken(string? value) =>
        value is { Length: 43 } && value.All(c =>
            c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');

    private static bool SafeEquals(string expected, string candidate)
    {
        var a = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        var b = SHA256.HashData(Encoding.UTF8.GetBytes(candidate));
        return CryptographicOperations.FixedTimeEquals(a, b) &&
            Encoding.UTF8.GetByteCount(candidate) >= 32;
    }

    public sealed record BrowserStartRequest(string? Device, int? Width, int? Height);

    public sealed record RedeemAkarnetGrant(Guid GrantId, Guid OrganizationId,
        Guid UserId, string? Token);
}
