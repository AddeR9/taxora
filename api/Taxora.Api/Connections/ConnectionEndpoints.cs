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

        // Private download endpoint: the report belongs to an authorized taxi organization,
        // not the login user's personal folder. Never return a raw disk path to the client.
        api.MapGet("/reports/{reportId:guid}/file", async (
            Guid reportId, HttpContext http, TaxoraDb db, IWebHostEnvironment env,
            AkarnetCloudBrowserClient cloudBrowser, CancellationToken ct) =>
        {
            var userId = Me(http);
            if (userId is null) return Results.Unauthorized();
            var docs = await (
                from document in db.SourceDocuments.AsNoTracking()
                join report in db.MonthlyReports.AsNoTracking()
                    on document.MonthlyReportId equals report.Id
                join membership in db.OrganizationMembers.AsNoTracking()
                    on document.OrganizationId equals membership.OrganizationId
                where report.Id == reportId &&
                      report.OrganizationId == document.OrganizationId &&
                      membership.UserId == userId.Value &&
                      (document.ValidationStatus == "pending_review" ||
                       document.ValidationStatus == "verified_empty")
                orderby document.CreatedAt descending
                select document).Take(1).ToListAsync(ct);
            if (docs.Count == 0) return Results.NotFound();
            var doc = docs[0];
            if (doc.LocalStorageKey.StartsWith("cloud:", StringComparison.Ordinal))
            {
                // The worker is private; its encrypted report archive is only
                // accessed after database membership has been checked here.
                var key = doc.LocalStorageKey.Split(':');
                if (key.Length != 3 ||
                    !Guid.TryParseExact(key[1], "N", out var cloudOrg) ||
                    !Guid.TryParseExact(key[2], "N", out var cloudRun) ||
                    cloudOrg != doc.OrganizationId || cloudRun != doc.SyncRunId)
                    return Results.NotFound();
                byte[]? bytes;
                try { bytes = await cloudBrowser.DownloadReportAsync(cloudOrg, cloudRun, ct); }
                catch { return Results.StatusCode(503); }
                if (bytes is null || bytes.LongLength != doc.ByteLength ||
                    !Convert.ToHexString(SHA256.HashData(bytes)).Equals(doc.Sha256,
                        StringComparison.OrdinalIgnoreCase))
                    return Results.NotFound();
                http.Response.Headers.CacheControl = "no-store, private";
                var cloudMime = Path.GetExtension(doc.FileName).ToLowerInvariant() == ".xlsx"
                    ? "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
                    : "application/vnd.ms-excel";
                return Results.File(bytes, cloudMime, fileDownloadName: doc.FileName,
                    enableRangeProcessing: false);
            }
            if (!env.IsDevelopment()) return Results.NotFound();
            // Find actual checked-out repo, even if dotnet is started from a subdirectory.
            DirectoryInfo? repo = new(env.ContentRootPath);
            while (repo is not null && !Directory.Exists(
                Path.Combine(repo.FullName, "integrations", "akarnet")))
                repo = repo.Parent;
            if (repo is null) return Results.NotFound();
            var archive = Path.GetFullPath(Path.Combine(
                repo.FullName, ".local", "akarnet", "portal-import"));
            var file = Path.GetFullPath(Path.Combine(repo.FullName, doc.LocalStorageKey));
            var comparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!file.StartsWith(archive + Path.DirectorySeparatorChar, comparison) ||
                !File.Exists(file)) return Results.NotFound();
            var mime = Path.GetExtension(file).ToLowerInvariant() == ".xlsx"
                ? "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
                : "application/vnd.ms-excel";
            return Results.File(File.OpenRead(file), mime,
                fileDownloadName: doc.FileName, enableRangeProcessing: false);
        });

        // Calculated from the exact, SHA-verified source document; never from browser input.
        api.MapGet("/reports/{reportId:guid}/summary", async (
            Guid reportId, HttpContext http, TaxoraDb db,
            IWebHostEnvironment env, AkarnetCloudBrowserClient cloudBrowser,
            CancellationToken ct) =>
        {
            var userId = Me(http);
            if (userId is null) return Results.Unauthorized();
            var document = await (
                from d in db.SourceDocuments.AsNoTracking()
                join r in db.MonthlyReports.AsNoTracking() on d.MonthlyReportId equals r.Id
                join member in db.OrganizationMembers.AsNoTracking()
                    on d.OrganizationId equals member.OrganizationId
                where r.Id == reportId && member.UserId == userId.Value &&
                    r.OrganizationId == d.OrganizationId && r.Source == "akarnet" &&
                    d.ValidationStatus == "pending_review"
                orderby d.CreatedAt descending
                select d).FirstOrDefaultAsync(ct);
            if (document is null) return Results.NotFound();
            var cloud = document.LocalStorageKey.StartsWith("cloud:",StringComparison.Ordinal);
            string? temporary = null;
            try
            {
                var path = AkarnetReportCalculator.VerifiedPath(env, document);
                if (cloud)
                {
                    var key = document.LocalStorageKey.Split(':');
                    if (key.Length != 3 ||
                        !Guid.TryParseExact(key[1],"N",out var orgId) ||
                        !Guid.TryParseExact(key[2],"N",out var runId) ||
                        orgId != document.OrganizationId || runId != document.SyncRunId)
                        return Results.NotFound();
                    var bytes = await cloudBrowser.DownloadReportAsync(orgId,runId,ct);
                    if (bytes is null || bytes.LongLength != document.ByteLength ||
                        !Convert.ToHexString(SHA256.HashData(bytes)).Equals(document.Sha256,
                            StringComparison.OrdinalIgnoreCase))
                        return Results.NotFound();
                    temporary = Path.Combine(Path.GetTempPath(),
                        "taxora-sum-"+Guid.NewGuid().ToString("N")+
                        Path.GetExtension(document.FileName));
                    await File.WriteAllBytesAsync(temporary,bytes,ct);
                    Array.Clear(bytes);
                    path = temporary;
                }
                else if (!env.IsDevelopment()) return Results.NotFound();
                if (path is null) return Results.NotFound();
                return Results.Ok(AkarnetReportCalculator.Calculate(path, document.Sha256));
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or
                UnauthorizedAccessException or FormatException or OverflowException or
                HttpRequestException)
            {
                return Results.UnprocessableEntity(new {
                    message = "Underlaget kunde inte beräknas säkert. Kontrollera originalfilen."
                });
            }
            finally
            {
                if (temporary is not null) try { File.Delete(temporary); } catch { }
            }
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
            var reports = await db.MonthlyReports.AsNoTracking()
                .Where(x => x.UserId == userId.Value)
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
