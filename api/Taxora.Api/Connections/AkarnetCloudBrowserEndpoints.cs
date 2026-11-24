using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;

namespace Taxora.Api.Connections;

/// <summary>
/// HTTPS same-origin frontend facade for the private Railway worker.
/// All customer routes require Taxora cookie, org-admin authorization and CSRF
/// for state changes. The worker has no public domain and only trusts API secret.
/// </summary>
public static class AkarnetCloudBrowserEndpoints
{
    public static void MapAkarnetCloudBrowserEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/account/akarnet/cloud-login");
        group.MapGet("/config", (IConfiguration cfg) =>
            Results.Ok(new { enabled = Enabled(cfg) })).RequireAuthorization();

        group.MapGet("/screenshot", async (HttpContext http, IConfiguration cfg,
            TaxoraDb db, AkarnetCloudBrowserClient worker, string sessionId,
            CancellationToken ct) =>
        {
            if (!Enabled(cfg)) return Results.NotFound();
            var scope = await ScopeAsync(http, db, ct);
            if (scope is null) return Results.Forbid();
            if (!ValidSessionId(sessionId)) return Results.BadRequest();
            try
            {
                var bytes = await worker.ScreenshotAsync(sessionId, scope.Value.Org,
                    scope.Value.User, ct);
                if (bytes is null) return Results.NotFound();
                http.Response.Headers.CacheControl = "no-store, private";
                return Results.File(bytes, "image/png");
            }
            catch (InvalidOperationException e) when (e.Message == "login_redirect_not_allowed")
            {
                return Results.Conflict(new {
                    message = "Åkarnet skickar inloggningen till en extern webbplats som ännu inte är godkänd i Taxora. Stäng fönstret och försök igen efter att vi verifierat inloggningsadressen."
                });
            }
            catch { return Results.StatusCode(503); }
        }).RequireAuthorization();

        group.MapPost("/action", async (HttpContext http, IAntiforgery csrf,
            IConfiguration cfg, TaxoraDb db, AkarnetCloudBrowserClient worker,
            BrowserAction input, CancellationToken ct) =>
        {
            if (!Enabled(cfg)) return Results.NotFound();
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest();
            var scope = await ScopeAsync(http, db, ct);
            if (scope is null) return Results.Forbid();
            if (input is null || !ValidSessionId(input.SessionId)) return Results.BadRequest();
            if (input.Kind is not ("click" or "type" or "key" or "scroll")) return Results.BadRequest();
            if (input.Kind == "type" && (input.Text is null || input.Text.Length > 256))
                return Results.BadRequest();
            try
            {
                var success = await worker.CommandAsync(input.SessionId, scope.Value.Org,
                    scope.Value.User, new {
                        organizationId = scope.Value.Org, userId = scope.Value.User,
                        kind = input.Kind, x = input.X, y = input.Y,
                        text = input.Text, key = input.Key, deltaY = input.DeltaY
                    }, "action", ct);
                return success ? Results.Ok(new { ok = true }) : Results.Conflict();
            }
            catch { return Results.StatusCode(503); }
        }).RequireAuthorization().RequireRateLimiting("cloud-input");

        group.MapPost("/finish", async (HttpContext http, IAntiforgery csrf,
            IConfiguration cfg, TaxoraDb db, AkarnetCloudBrowserClient worker,
            BrowserSession input, CancellationToken ct) =>
        {
            if (!Enabled(cfg)) return Results.NotFound();
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest();
            var scope = await ScopeAsync(http, db, ct);
            if (scope is null) return Results.Forbid();
            if (input is null || !ValidSessionId(input.SessionId)) return Results.BadRequest();
            try
            {
                var status = await worker.FinishAsync(input.SessionId, scope.Value.Org,
                    scope.Value.User, ct);
                return status is "connected" or "login_required" or "account_already_linked"
                    or "identity_mismatch" or "session_ended"
                    ? Results.Ok(new { status }) : Results.StatusCode(503);
            }
            catch { return Results.StatusCode(503); }
        }).RequireAuthorization().RequireRateLimiting("cloud-verify");

        group.MapPost("/close", async (HttpContext http, IAntiforgery csrf,
            IConfiguration cfg, TaxoraDb db, AkarnetCloudBrowserClient worker,
            BrowserSession input, CancellationToken ct) =>
        {
            if (!Enabled(cfg)) return Results.NotFound();
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest();
            var scope = await ScopeAsync(http, db, ct);
            if (scope is null) return Results.Forbid();
            if (input is null || !ValidSessionId(input.SessionId)) return Results.BadRequest();
            try
            {
                await worker.CloseAsync(input.SessionId, scope.Value.Org, scope.Value.User, ct);
                return Results.Ok(new { closed = true });
            }
            catch { return Results.StatusCode(503); }
        }).RequireAuthorization();

        // Internal calls from the authenticated broker only. Never accept
        // client-provided external email through an authenticated browser route.
        group.MapPost("/verify-identity", async (HttpContext http, IConfiguration cfg,
            TaxoraDb db, VerifiedAccountRequest input, CancellationToken ct) =>
        {
            if (!WorkerAuthenticated(http, cfg)) return Results.Unauthorized();
            if (input is null || input.OrganizationId == Guid.Empty ||
                input.UserId == Guid.Empty || !ValidEmail(input.AuthenticatedEmail))
                return Results.BadRequest();

            var membership = await AuthorizedAsync(db, input.OrganizationId,
                input.UserId, requireConsumedGrant: true, ct);
            if (!membership) return Results.Forbid();

            var normalized = input.AuthenticatedEmail!.Trim().ToLowerInvariant();
            var key = cfg["Akarnet:IdentityHmacKey"];
            if (Encoding.UTF8.GetByteCount(key ?? "") < 32) return Results.StatusCode(503);
            var fingerprint = Convert.ToHexString(HMACSHA256.HashData(
                Encoding.UTF8.GetBytes(key!),
                Encoding.UTF8.GetBytes("akarnet:" + normalized))).ToLowerInvariant();

            if (await db.ProviderConnections.AsNoTracking().AnyAsync(x =>
                x.Provider == "akarnet" &&
                x.ExternalIdentityFingerprint == fingerprint &&
                x.OrganizationId != input.OrganizationId, ct))
                return Results.Conflict(new { code = "account_already_linked" });

            var provider = await db.ProviderConnections.SingleOrDefaultAsync(x =>
                x.OrganizationId == input.OrganizationId && x.Provider == "akarnet", ct);
            if (provider?.ExternalIdentityFingerprint is string existing &&
                existing != fingerprint) return Results.Forbid();

            var legacy = await db.AkarnetConnections.SingleOrDefaultAsync(x =>
                x.UserId == input.UserId, ct);
            if (legacy is not null &&
                (legacy.OrganizationId != input.OrganizationId ||
                (legacy.ExternalAccountKey is not null &&
                legacy.ExternalAccountKey != fingerprint))) return Results.Forbid();

            if (legacy is null) {
                legacy = new AkarnetConnection {
                    UserId = input.UserId, OrganizationId = input.OrganizationId
                };
                db.AkarnetConnections.Add(legacy);
            }
            if (provider is null) {
                provider = new ProviderConnection {
                    OrganizationId = input.OrganizationId, Provider = "akarnet"
                };
                db.ProviderConnections.Add(provider);
            }
            legacy.ExternalAccountKey = fingerprint;
            legacy.UpdatedAt = DateTimeOffset.UtcNow;
            provider.ExternalIdentityFingerprint = fingerprint;
            provider.IdentityType = "akarnet_authenticated_header_email";
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException) { return Results.Conflict(); }
            return Results.Ok(new { verified = true });
        });

        group.MapPost("/session-saved", async (HttpContext http, IConfiguration cfg,
            TaxoraDb db, BrokerSessionSaved input, CancellationToken ct) =>
        {
            if (!WorkerAuthenticated(http, cfg)) return Results.Unauthorized();
            if (input is null || !await AuthorizedAsync(db, input.OrganizationId,
                input.UserId, requireConsumedGrant: true, ct)) return Results.Forbid();
            var legacy = await db.AkarnetConnections.SingleOrDefaultAsync(x =>
                x.UserId == input.UserId && x.OrganizationId == input.OrganizationId, ct);
            var provider = await db.ProviderConnections.SingleOrDefaultAsync(x =>
                x.OrganizationId == input.OrganizationId && x.Provider == "akarnet", ct);
            if (legacy?.ExternalAccountKey is null ||
                provider?.ExternalIdentityFingerprint != legacy.ExternalAccountKey)
                return Results.Conflict();
            var now = DateTimeOffset.UtcNow;
            legacy.Status = "connected";
            legacy.SessionSecretReference = "worker-vault:" + input.OrganizationId.ToString("N");
            legacy.LastAuthenticatedAt = now;
            legacy.SessionVersion++;
            legacy.UpdatedAt = now;
            provider!.Status = "connected";
            provider.SessionSecretReference = legacy.SessionSecretReference;
            provider.LastAuthenticatedAt = now;
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { connected = true });
        });
    }

    private static bool Enabled(IConfiguration cfg) =>
        string.Equals(cfg["AkarnetCloud:EnableLoginGrants"], "true",
            StringComparison.OrdinalIgnoreCase) &&
        Encoding.UTF8.GetByteCount(cfg["AkarnetCloud:WorkerSecret"] ?? "") >= 32 &&
        !string.IsNullOrWhiteSpace(cfg["AkarnetCloud:BrokerPrivateUrl"]);

    private static bool WorkerAuthenticated(HttpContext http, IConfiguration cfg)
    {
        if (!Enabled(cfg)) return false;
        var expected = cfg["AkarnetCloud:WorkerSecret"]!;
        var provided = http.Request.Headers["X-Taxora-Worker-Key"].ToString();
        return Encoding.UTF8.GetByteCount(provided) >= 32 &&
            CryptographicOperations.FixedTimeEquals(
                SHA256.HashData(Encoding.UTF8.GetBytes(expected)),
                SHA256.HashData(Encoding.UTF8.GetBytes(provided)));
    }

    private static async Task<(Guid User, Guid Org)?> ScopeAsync(
        HttpContext http, TaxoraDb db, CancellationToken ct)
    {
        if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var user))
            return null;
        var membership = await db.OrganizationMembers.AsNoTracking()
            .Where(x => x.UserId == user)
            .Select(x => new { x.OrganizationId, x.Role }).Take(2).ToListAsync(ct);
        if (membership.Count != 1 || membership[0].Role is not ("owner" or "admin"))
            return null;
        var org = membership[0].OrganizationId;
        var provider = await db.Organizations.AsNoTracking()
            .Where(x => x.Id == org).Select(x => x.SelectedReportingCenterId)
            .FirstOrDefaultAsync(ct);
        return provider == "akarnet" ? (user, org) : null;
    }

    private static async Task<bool> AuthorizedAsync(TaxoraDb db, Guid org, Guid user,
        bool requireConsumedGrant, CancellationToken ct)
    {
        if (org == Guid.Empty || user == Guid.Empty) return false;
        if (!await db.OrganizationMembers.AsNoTracking().AnyAsync(m =>
            m.UserId == user && m.OrganizationId == org &&
            (m.Role == "owner" || m.Role == "admin"), ct)) return false;
        return !requireConsumedGrant || await db.AkarnetLoginGrants.AsNoTracking()
            .AnyAsync(x => x.OrganizationId == org && x.UserId == user &&
                x.Status == "consumed" && x.ConsumedAt > DateTimeOffset.UtcNow.AddMinutes(-12), ct);
    }

    private static bool ValidSessionId(string? value) =>
        value is { Length: 43 } && value.All(c =>
            c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');

    private static bool ValidEmail(string? value) =>
        value is { Length: > 2 and <= 254 } &&
        Regex.IsMatch(value.Trim(), @"^[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}$");

    public sealed record BrowserSession(string SessionId);
    public sealed record BrowserAction(string SessionId, string Kind,
        int? X, int? Y, string? Text, string? Key, int? DeltaY);
    public sealed record VerifiedAccountRequest(Guid OrganizationId,
        Guid UserId, string? AuthenticatedEmail);
    public sealed record BrokerSessionSaved(Guid OrganizationId, Guid UserId);
}
