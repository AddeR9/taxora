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
        api.MapPost("/notifications/read", async (Guid[] ids, HttpContext http, IAntiforgery csrf, TaxoraDb db, CancellationToken ct) =>
        {
            var userId = Me(http);
            if (userId is null) return Results.Unauthorized();
            if (!await csrf.IsRequestValidAsync(http) || ids.Length > 30) return Results.BadRequest();
            var now = DateTimeOffset.UtcNow;
            await db.ReportNotices.Where(x => x.UserId == userId.Value && ids.Contains(x.Id) && x.ReadAt == null)
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.ReadAt, (DateTimeOffset?)now), ct);
            return Results.Ok(new { readAt = now });
        });
    }
}
