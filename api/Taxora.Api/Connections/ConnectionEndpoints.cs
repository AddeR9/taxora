using Taxora.Api.Accounting;
using System.Security.Claims;
using System.Net;
using System.IO;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;
using Taxora.Api.Organizations;

namespace Taxora.Api.Connections;

public static class ConnectionEndpoints
{
    public static void MapConnectionEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/account").RequireAuthorization();
        static Guid? Me(HttpContext http) =>
            Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

        api.MapGet("/akarnet", async (HttpContext http, TaxoraDb db,
            LocalAkarnetBridge bridge, AkarnetCloudBrowserClient cloudBrowser,
            IConfiguration cfg, CancellationToken ct) =>
        {
            var userId = Me(http);
            if (userId is null) return Results.Unauthorized();
            var connection = await db.AkarnetConnections.AsNoTracking()
                .FirstOrDefaultAsync(x => x.UserId == userId.Value, ct);
            var sessionSaved = connection?.OrganizationId is Guid localOrg &&
                bridge.HasSavedSession(localOrg);
            if (!sessionSaved && connection?.OrganizationId is Guid cloudOrg &&
                string.Equals(cfg["AkarnetCloud:EnableLoginGrants"], "true",
                    StringComparison.OrdinalIgnoreCase))
            {
                try { sessionSaved = await cloudBrowser.HasSessionAsync(cloudOrg, ct); }
                catch { /* unavailable worker does not imply a verified session */ }
            }
            return Results.Ok(new
            {
                status = connection?.Status ?? "not_connected",
                // Never signal connected merely because a button was pressed.
                // A verified identity is separate from a usable provider session.
                connected = connection?.ExternalAccountKey is not null,
                sessionSaved,
                connectionId = connection?.Id,
                lastExportedAt = connection?.LastExportedAt,
                note = connection?.Status == "pending_auth" ?
                    "Inloggning i Åkarnet måste fortfarande genomföras. Ingen rapport hämtas." : null
            });
        });

        api.MapPost("/akarnet/request", async (HttpContext http, IAntiforgery antiforgery,
            TaxoraDb db, CancellationToken ct) =>
        {
            if (!await antiforgery.IsRequestValidAsync(http))
                return Results.BadRequest(new { message = "Uppdatera sidan och försök igen." });
            var userId = Me(http);
            if (userId is null) return Results.Unauthorized();
            var orgId = await TaxiOrganizationProvisioning.EnsureSingleOrganizationAsync(db, userId.Value, ct);
            if (orgId is null)
                return Results.Conflict(new { message = "Välj vilket åkeri du administrerar innan du ansluter Åkarnet." });
            var conn = await db.AkarnetConnections.FirstOrDefaultAsync(x => x.UserId == userId.Value, ct);
            if (conn is null)
            {
                conn = new AkarnetConnection { UserId = userId.Value, OrganizationId = orgId };
                db.AkarnetConnections.Add(conn);
            }
            else if (conn.ExternalAccountKey is not null)
            {
                // Reconnect must authenticate SAME verified external identity. Switching is not implicit.
                return Results.Conflict(new { message = "Kontot är redan bundet till en Åkarnet-identitet. Återanslutning får inte byta konto automatiskt." });
            }
            conn.OrganizationId ??= orgId;
            conn.Status = "pending_auth";
            conn.UpdatedAt = DateTimeOffset.UtcNow;
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException) { return Results.Conflict(new { message = "En annan anslutningsbegäran pågår. Uppdatera sidan." }); }
            return Results.Ok(new
            {
                status = "pending_auth",
                message = "Anslutningsbegäran sparad. Själva Åkarnet-inloggningen är ännu inte integrerad."
            });
        });

        // Local Windows bridge only: the browser and API run on the same
        // developer computer. Production browser authentication is NOT here.
        api.MapPost("/akarnet/start", async (
            HttpContext http, IAntiforgery antiforgery, IWebHostEnvironment env,
            TaxoraDb db, LocalAkarnetBridge bridge, CancellationToken ct) =>
        {
            if (!await antiforgery.IsRequestValidAsync(http))
                return Results.BadRequest(new { message = "Uppdatera sidan och försök igen." });
            if (!env.IsDevelopment() ||
                http.Connection.RemoteIpAddress is not IPAddress remote ||
                !IPAddress.IsLoopback(remote) ||
                !new[] { "localhost", "127.0.0.1" }.Contains(http.Request.Host.Host))
                return Results.NotFound();
            var origin = http.Request.Headers.Origin.ToString();
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var parsedOrigin) ||
                parsedOrigin.Scheme != "http" ||
                (parsedOrigin.Host != "localhost" && parsedOrigin.Host != "127.0.0.1"))
                return Results.Forbid();

            var userId = Me(http);
            if (userId is null) return Results.Unauthorized();
            if (!bridge.Available)
                return Results.Problem(
                    detail: "Lokal Åkarnet-brygga är inte konfigurerad. Kontrollera Node, Chrome och en beständig HMAC-nyckel.",
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            var orgId = await TaxiOrganizationProvisioning.EnsureSingleOrganizationAsync(
                db, userId.Value, ct);
            if (orgId is null)
                return Results.Conflict(new { message = "Välj vilket åkeri du administrerar." });
            try
            {
                var runId = await bridge.StartAsync(userId.Value, orgId.Value, null, ct);
                return Results.Accepted("/api/account/sync/activity", new {
                    runId, status = "awaiting_login",
                    message = "Åkarnets inloggningsfönster öppnas på datorn. Logga in där. Taxora uppdateras automatiskt efteråt."
                });
            }
            catch (InvalidOperationException ex)
            {
                var message = ex.Message switch {
                    "sync_already_running" => "En hämtning pågår redan för åkeriet. Se aktuell status i rapportöversikten.",
                    "local_bridge_busy" => "Playwright arbetar redan med en rapport på den här datorn.",
                    "not_organization_admin" => "Du behöver administratörsbehörighet för åkeriet.",
                    _ => "Kunde inte starta Åkarnet-inloggningen. Kontrollera lokal installation."
                };
                return Results.Conflict(new { message });
            }
            catch (DbUpdateException)
            {
                return Results.Conflict(new { message = "En annan hämtning startade precis. Uppdatera sidan." });
            }
        }).RequireRateLimiting("bridge-start");

        // Month-specific collection. Reuses the exact same identity-bound vault.
        // Restricted to a loopback developer API until hosted session services exist.
        api.MapPost("/akarnet/collect", async (
            HttpContext http, IAntiforgery antiforgery, IWebHostEnvironment env,
            TaxoraDb db, LocalAkarnetBridge bridge,
            CollectAkarnetMonth body, CancellationToken ct) =>
        {
            if (!await antiforgery.IsRequestValidAsync(http))
                return Results.BadRequest(new { message = "Uppdatera sidan och försök igen." });
            if (!env.IsDevelopment() ||
                http.Connection.RemoteIpAddress is not IPAddress remote ||
                !IPAddress.IsLoopback(remote) ||
                !new[] { "localhost", "127.0.0.1" }.Contains(http.Request.Host.Host))
                return Results.NotFound();
            var origin = http.Request.Headers.Origin.ToString();
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var parsedOrigin) ||
                parsedOrigin.Scheme != "http" ||
                (parsedOrigin.Host != "localhost" && parsedOrigin.Host != "127.0.0.1"))
                return Results.Forbid();

            var userId = Me(http);
            if (userId is null) return Results.Unauthorized();
            if (body is null || !System.Text.RegularExpressions.Regex.IsMatch(
                body.Period ?? "", @"^20\d{2}-(0[1-9]|1[0-2])$") ||
                !DateOnly.TryParseExact(body.Period + "-01", "yyyy-MM-dd",
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var period))
                return Results.BadRequest(new { message = "Välj en giltig avslutad månad." });

            if (!bridge.Available)
                return Results.Problem(statusCode: 503,
                    detail: "Lokal Åkarnet-brygga eller sessionsnyckel saknas.");

            var orgId = await TaxiOrganizationProvisioning.EnsureSingleOrganizationAsync(
                db, userId.Value, ct);
            if (orgId is null)
                return Results.Conflict(new { message = "Välj först ditt åkeri." });
            try
            {
                var runId = await bridge.StartAsync(userId.Value, orgId.Value, period, ct);
                return Results.Accepted("/api/account/sync/activity", new {
                    runId, period = body.Period,
                    message = "Hämtning startad. Taxora försöker använda din sparade Åkarnet-session."
                });
            }
            catch (InvalidOperationException ex)
            {
                return ex.Message switch {
                    "invalid_period" => Results.BadRequest(new {
                        message = "Välj en avslutad månad från innevarande år eller de två föregående kalenderåren."
                    }),
                    "sync_already_running" or "local_bridge_busy" => Results.Conflict(new {
                        code = "sync_already_running",
                        message = "Taxora arbetar redan med en rapport. Vänta tills statusen är klar. Ingen ny hämtning har startats."
                    }),
                    "not_organization_admin" => Results.Forbid(),
                    _ => Results.Conflict(new { message = "Kunde inte starta månadshämtningen." })
                };
            }
            catch (DbUpdateException)
            {
                return Results.Conflict(new { message = "En hämtning har redan startats." });
            }
        }).RequireRateLimiting("bridge-start");

        // All report reads are scoped to the caller's organization before accessing the archive.
        static IQueryable<MonthlyReport> MemberReports(TaxoraDb db, Guid uid) =>
            db.MonthlyReports.AsNoTracking().Where(r => r.OrganizationId != null &&
                db.OrganizationMembers.Any(m => m.OrganizationId == r.OrganizationId && m.UserId == uid));

        api.MapGet("/reports/{reportId:guid}/file", async (
            Guid reportId, HttpContext http, TaxoraDb db, IWebHostEnvironment env,
            AkarnetCloudBrowserClient cloudBrowser, IAccountingObjectStore store, CancellationToken ct) =>
        {
            var uid = Me(http);
            if (uid is null) return Results.Unauthorized();
            var scope = MemberReports(db, uid.Value).Where(r => r.Id == reportId);
            var report = await scope.FirstOrDefaultAsync(ct);
            if (report is null) return Results.NotFound();
            return await ReportReadService.DownloadAsync(db, report, http, env, cloudBrowser, store, () => scope.AnyAsync(ct), ct);
        });

        api.MapGet("/reports/{reportId:guid}/details", async (
            Guid reportId, HttpContext http, TaxoraDb db, IWebHostEnvironment env,
            AkarnetCloudBrowserClient cloudBrowser, IAccountingObjectStore store, CancellationToken ct) =>
        {
            var uid = Me(http);
            if (uid is null) return Results.Unauthorized();
            var scope = MemberReports(db, uid.Value).Where(r => r.Id == reportId);
            var report = await scope.FirstOrDefaultAsync(ct);
            if (report is null) return Results.NotFound();
            var details = await ReportReadService.DetailsAsync(db, report, env, cloudBrowser, store, ct);
            if (!await scope.AnyAsync(ct)) return Results.NotFound();
            http.Response.Headers.CacheControl = "no-store, private";
            return Results.Ok(details);
        });

        // Retain the existing summary contract for older clients.
        api.MapGet("/reports/{reportId:guid}/summary", async (
            Guid reportId, HttpContext http, TaxoraDb db, IWebHostEnvironment env,
            AkarnetCloudBrowserClient cloudBrowser, IAccountingObjectStore store, CancellationToken ct) =>
        {
            var uid = Me(http);
            if (uid is null) return Results.Unauthorized();
            var scope = MemberReports(db, uid.Value).Where(r => r.Id == reportId && r.Source == "akarnet");
            var report = await scope.FirstOrDefaultAsync(ct);
            if (report is null) return Results.NotFound();
            var details = await ReportReadService.DetailsAsync(db, report, env, cloudBrowser, store, ct);
            if (!await scope.AnyAsync(ct)) return Results.NotFound();
            http.Response.Headers.CacheControl = "no-store, private";
            return details.Summary is null ? Results.UnprocessableEntity(new { message = "Underlaget kunde inte beräknas säkert." }) : Results.Ok(details.Summary);
        });

        // Read-only, authenticated status feed. A real worker (not React) will
        // create and advance these records once the external login bridge exists.
        api.MapGet("/sync/activity", async (HttpContext http, TaxoraDb db, CancellationToken ct) =>
        {
            var userId = Me(http);
            if (userId is null) return Results.Unauthorized();
            var organizationIds = await db.OrganizationMembers.AsNoTracking()
                .Where(x => x.UserId == userId.Value)
                .Select(x => x.OrganizationId).Take(2).ToListAsync(ct);
            if (organizationIds.Count > 1)
                return Results.Conflict(new { message = "Välj ett åkeri för att se hämtningsstatus." });
            if (organizationIds.Count == 0)
                return Results.Ok(new { run = (object?)null });

            var run = await db.SyncRuns.AsNoTracking()
                .Where(x => x.OrganizationId == organizationIds[0] && x.Provider == "akarnet")
                // Prefer an active job over a newer completed job:
                // there can only be one active local bridge per organization.
                .OrderByDescending(x => x.State == "queued" ||
                    x.State == "awaiting_login" || x.State == "fetching" ||
                    x.State == "validating")
                .ThenByDescending(x => x.CreatedAt)
                .Select(x => new {
                    x.Id, x.Provider, x.Period, x.Trigger, x.State,
                    x.FailureCode, x.CreatedAt, x.UpdatedAt, x.FinishedAt
                })
                .FirstOrDefaultAsync(ct);

            return Results.Ok(new { run });
        });

        api.MapGet("/reports", async (HttpContext http, TaxoraDb db, CancellationToken ct) =>
        {
            var userId = Me(http);
            if (userId is null) return Results.Unauthorized();
            var reports = await MemberReports(db, userId.Value)
                .OrderByDescending(x => x.Period)
                .Select(x => new { x.Id, x.Period, x.Source, x.Status, x.CreatedAt,
                    hasFile = db.SourceDocuments.Any(d => d.MonthlyReportId == x.Id &&
                        d.OrganizationId == x.OrganizationId) })
                .Take(100).ToListAsync(ct);
            return Results.Ok(reports);
        });
        api.MapGet("/notifications", async (HttpContext http, TaxoraDb db, CancellationToken ct) =>
        {
            var userId = Me(http);
            if (userId is null) return Results.Unauthorized();
            var notices = await db.ReportNotices.AsNoTracking()
                .Where(x => x.UserId == userId.Value)
                .OrderByDescending(x => x.CreatedAt)
                .Select(x => new { x.Id, x.Message, x.CreatedAt, x.ReadAt })
                .Take(30).ToListAsync(ct);
            return Results.Ok(notices);
        });
    }
    public sealed record CollectAkarnetMonth(string? Period);
}
