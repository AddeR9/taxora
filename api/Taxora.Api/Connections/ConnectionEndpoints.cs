using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;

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
                // The local Playwright pilot is not a Taxora API connector.
                // Never offer a functional login button until server verification exists.
                canAuthenticate = false,
                lastExportedAt = connection?.LastExportedAt,
                note = connection?.Status == "pending_auth" ?
                    "Inloggning i Åkarnet måste fortfarande genomföras. Ingen rapport hämtas." : null
            });
        });

        api.MapPost("/akarnet/request", async (HttpContext http, IAntiforgery antiforgery) =>
        {
            if (!await antiforgery.IsRequestValidAsync(http))
                return Results.BadRequest(new { message = "Uppdatera sidan och försök igen." });
            if (Me(http) is null) return Results.Unauthorized();

            // An unconnected prototype must not create a "pending_auth" record
            // that looks like a working sign-in process. No user credentials
            // or external identity can be accepted from this HTTP request.
            return Results.Json(new
            {
                code = "akarnet_auth_unavailable",
                message = "Åkarnet-anslutningen är ännu inte tillgänglig. Ingen inloggning har startat."
            }, statusCode: StatusCodes.Status503ServiceUnavailable);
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
