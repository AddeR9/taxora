using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;

namespace Taxora.Api.Reports;

public sealed record HistoricalReportRequest(string? Period);

public static class ReportSyncEndpoints
{
    public static void MapReportSyncEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/account/reports/requests").RequireAuthorization();

        group.MapGet("", async (HttpContext http, TaxoraDb db, CancellationToken ct) =>
        {
            if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
                return Results.Unauthorized();
            http.Response.Headers.CacheControl = "no-store";
            var jobs = await db.ReportSyncJobs.AsNoTracking()
                .Where(job => job.UserId == userId)
                .OrderByDescending(job => job.Period)
                .Take(48)
                .Select(job => new
                {
                    job.Id,
                    job.Period,
                    job.Source,
                    job.Status,
                    job.RequestSource,
                    job.RequestedAt,
                    job.UpdatedAt,
                    job.AttemptCount,
                    job.LastErrorCode
                }).ToListAsync(ct);
            return Results.Ok(jobs.Select(job => new
            {
                job.Id,
                period = job.Period.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                job.Source,
                job.Status,
                job.RequestSource,
                job.RequestedAt,
                job.UpdatedAt,
                job.AttemptCount,
                job.LastErrorCode
            }));
        });

        group.MapPost("", async (HistoricalReportRequest input,
            HttpContext http, IAntiforgery antiforgery, TaxoraDb db,
            CancellationToken ct) =>
        {
            if (!await antiforgery.IsRequestValidAsync(http))
                return Results.BadRequest(new { message = "Uppdatera sidan och försök igen." });
            if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
                return Results.Unauthorized();
            if (!ReportMonth.TryParse(input.Period, out var period) ||
                !ReportMonth.InUserWindow(period, DateTimeOffset.UtcNow))
            {
                return Results.BadRequest(new
                {
                    message = "Välj en av de senaste 12 avslutade kalendermånaderna."
                });
            }
            // Customers may request new months only after real server-verified login.
            // Existing failed/queued periods remain in the database and can be
            // resumed after the same external account is reauthenticated.
            var connection = await db.AkarnetConnections.AsNoTracking()
                .FirstOrDefaultAsync(c => c.UserId == userId, ct);
            if (!ReportSyncQueue.HasVerifiedConnection(connection))
            {
                return Results.Conflict(new
                {
                    code = "source_auth_required",
                    message = "Anslut och verifiera ditt Åkarnet-konto innan du begär en ny rapport."
                });
            }
            var job = await ReportSyncQueue.QueueAsync(db, userId, period, "manual", ct);
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new
            {
                period = job.Period.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                job.Status,
                message = job.Status switch
                {
                    "queued" => "Rapportbegäran köad. Hämtningen startar när Åkarnet-connectorn är driftsatt.",
                    "running" => "Hämtning pågår.",
                    "awaiting_connection" => "Begäran sparad. Åkarnet måste anslutas innan hämtningen kan göras.",
                    "reauth_required" => "Begäran sparad. Återanslut det bundna Åkarnet-kontot för att fortsätta.",
                    _ => "Rapportbegäran sparad."
                }
            });
        }).RequireRateLimiting("report-request");
    }
}
