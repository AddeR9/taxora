using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;

namespace Taxora.Api.Admin;

// Preview only. Explicit immutable user IDs, never email, agency membership or client roles.
// No document contents, personal contact data, mutations or impersonation in V1.
public static class AdminEndpoints
{
    public static void MapAdminEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/admin");
        group.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            http.Response.Headers.CacheControl = "no-store";
            var config = http.RequestServices.GetRequiredService<IConfiguration>();
            var env = http.RequestServices.GetRequiredService<IWebHostEnvironment>();
            var logger = http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Taxora.Admin.Access");
            // Outside local Development the existing staging Basic gate must also be active.
            // Production must never be configured with Admin:EnablePreview.
            if (!config.GetValue<bool>("Admin:EnablePreview") ||
                (!env.IsDevelopment() && string.IsNullOrWhiteSpace(config["Staging:PreviewPassword"])))
                return Results.NotFound();
            if (http.User.Identity?.IsAuthenticated != true ||
                !Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor))
                return Results.Unauthorized();
            var allowed = (config["Admin:UserIds"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(value => Guid.TryParse(value, out var id) && id == actor);
            if (!allowed)
            {
                logger.LogWarning("Admin access denied: actor={ActorId}, endpoint={Endpoint}", actor, http.Request.Path);
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }
            logger.LogInformation("Admin read: actor={ActorId}, endpoint={Endpoint}, trace={TraceId}", actor, http.Request.Path, http.TraceIdentifier);
            return await next(context);
        });

        group.MapGet("/overview", async (TaxoraDb db, CancellationToken ct) =>
        {
            var documents = db.AccountingDocuments.AsNoTracking().Where(d => d.ExcludedAt == null);
            return Results.Ok(new {
                organizations = await db.Organizations.CountAsync(ct),
                agencies = await db.AccountingAgencies.CountAsync(ct),
                documents = await documents.CountAsync(ct),
                failedDocuments = await documents.CountAsync(d => d.AnalysisState == "failed" || d.PostingHintState == "failed", ct)
            });
        });

        group.MapGet("/organizations", async (TaxoraDb db, string? q, int? page, CancellationToken ct) =>
        {
            var query = db.Organizations.AsNoTracking();
            var term = (q ?? "").Trim();
            if (term.Length > 100) return Results.BadRequest();
            if (term.Length > 0) query = query.Where(o => o.DisplayName.ToLower().Contains(term.ToLower()));
            var index = Math.Clamp(page ?? 1, 1, 100000);
            var total = await query.CountAsync(ct);
            var items = await query.OrderByDescending(o => o.CreatedAt).ThenBy(o => o.Id).Skip((index - 1) * 50).Take(50)
                .Select(o => new { o.Id, name = o.DisplayName, status = o.ProfileStatus, o.CreatedAt,
                    members = db.OrganizationMembers.Count(m => m.OrganizationId == o.Id),
                    documents = db.AccountingDocuments.Count(d => d.OrganizationId == o.Id && d.ExcludedAt == null) }).ToListAsync(ct);
            return Results.Ok(new { items, total, page = index });
        });

        group.MapGet("/agencies", async (TaxoraDb db, string? q, int? page, CancellationToken ct) =>
        {
            var query = db.AccountingAgencies.AsNoTracking();
            var term = (q ?? "").Trim();
            if (term.Length > 100) return Results.BadRequest();
            if (term.Length > 0) query = query.Where(o => o.Name.ToLower().Contains(term.ToLower()));
            var index = Math.Clamp(page ?? 1, 1, 100000);
            var total = await query.CountAsync(ct);
            var items = await query.OrderByDescending(o => o.CreatedAt).ThenBy(o => o.Id).Skip((index - 1) * 50).Take(50)
                .Select(o => new { o.Id, o.Name, status = o.DirectoryStatus, o.CreatedAt,
                    members = db.AgencyMembers.Count(m => m.AgencyId == o.Id),
                    clients = db.AgencyClientLinks.Count(l => l.AgencyId == o.Id && l.ActivatedAt != null && l.Status == "active") }).ToListAsync(ct);
            return Results.Ok(new { items, total, page = index });
        });

        group.MapGet("/exceptions", async (TaxoraDb db, int? page, string? q, string? failure, CancellationToken ct) =>
        {
            var query = db.AccountingDocuments.AsNoTracking().Where(d => d.ExcludedAt == null &&
                (d.AnalysisState == "failed" || d.PostingHintState == "failed"));
            var term = (q ?? "").Trim().ToLowerInvariant();
            if (term.Length > 100 || failure is not (null or "" or "analysis" or "posting")) return Results.BadRequest();
            if (failure == "analysis") query = query.Where(d => d.AnalysisState == "failed");
            if (failure == "posting") query = query.Where(d => d.PostingHintState == "failed");
            if (term.Length > 0) query = query.Where(d => db.Organizations.Any(o =>
                o.Id == d.OrganizationId && o.DisplayName.ToLower().Contains(term)));
            var index = Math.Clamp(page ?? 1, 1, 100000);
            var total = await query.CountAsync(ct);
            var items = await (from d in query join o in db.Organizations.AsNoTracking() on d.OrganizationId equals o.Id
                orderby d.CreatedAt descending, d.Id
                select new { d.Id, d.OrganizationId, organization = o.DisplayName, d.Kind, d.Period, d.CreatedAt,
                    d.AnalysisState, d.PostingHintState }).Skip((index - 1) * 50).Take(50).ToListAsync(ct);
            return Results.Ok(new { items, total, page = index });
        });
    }
}
