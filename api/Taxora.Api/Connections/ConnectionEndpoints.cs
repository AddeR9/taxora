using System.Security.Claims;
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

        api.MapGet("/akarnet", async (HttpContext http, TaxoraDb db, CancellationToken ct) =>
        {
            var userId = Me(http);
            if (userId is null) return Results.Unauthorized();
            var connection = await db.AkarnetConnections.AsNoTracking()
                .FirstOrDefaultAsync(x => x.UserId == userId.Value, ct);
            return Results.Ok(new
            {
                status = connection?.Status ?? "not_connected",
                // Never signal connected merely because a button was pressed.
                connected = connection?.Status == "connected" && connection.ExternalAccountKey is not null,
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
                .OrderByDescending(x => x.CreatedAt)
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
                .Select(x => new { x.Id, x.Period, x.Source, x.Status, x.CreatedAt })
                .Take(24).ToListAsync(ct);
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
}
