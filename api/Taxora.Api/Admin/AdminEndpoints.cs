using System.Security.Claims;
using System.Security.Cryptography;
using Taxora.Api.Accounting;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;

namespace Taxora.Api.Admin;

// Preview only. Explicit immutable user IDs, never email, agency membership or client roles.
// Staging review and superadmin corrections only. No posting or impersonation.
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
            if (!AdminSession.Enabled(config, env)) return Results.NotFound();
            if (http.User.Identity?.IsAuthenticated != true ||
                !Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor))
                return Results.Unauthorized();
            var role = await AdminSession.ActiveRole(http, actor, config);
            var segments = (http.Request.Path.Value ?? "").Split('/', StringSplitOptions.RemoveEmptyEntries);
            var supportRoute = HttpMethods.IsGet(http.Request.Method) && segments.Length is >= 3 and <= 5 &&
                segments[0] == "api" && segments[1] == "admin" && segments[2] == "exceptions" &&
                (segments.Length == 3 || (Guid.TryParse(segments[3], out _) &&
                    (segments.Length == 4 || segments[4] == "original")));
            if (role is null || (role != "superadmin" && !supportRoute))
            {
                logger.LogWarning("Admin access denied: actor={ActorId}, endpoint={Endpoint}", actor, http.Request.Path);
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }
            logger.LogInformation("Admin request: actor={ActorId}, method={Method}, endpoint={Endpoint}, trace={TraceId}", actor, http.Request.Method, http.Request.Path, http.TraceIdentifier);
            return await next(context);
        });

        AdminCorrections.Map(group);
        AdminManualPosting.Map(group);
        PlacementKnowledgeEndpoints.Map(group);
        ExpenseDiscoveryEndpoints.Map(group);
        AutoPostingShadowEndpoints.Map(group);
        AccountRuleEndpoints.Map(group,app);
        SharedExpenseEndpoints.Map(group);
        AdminDocumentDiagnostics.Map(group);
        BankIntakeEndpoints.MapAdmin(group);

        group.MapGet("/overview", async (TaxoraDb db, IConfiguration config, CancellationToken ct) =>
            Results.Ok(await AdminDocumentDiagnostics.Overview(db,PlacementEnabled(config),ct)));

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

        group.MapGet("/exceptions", async (TaxoraDb db, IConfiguration config, int? page, string? q, string? failure, CancellationToken ct) =>
        {
            var query = Exceptions(db, PlacementEnabled(config));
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
                select new { d.Id, d.OrganizationId, organization = o.DisplayName, d.FileName, d.Kind, d.Period, d.CreatedAt,
                    d.AnalysisState, d.PostingHintState }).Skip((index - 1) * 50).Take(50).ToListAsync(ct);
            return Results.Ok(new { items, total, page = index });
        });
        group.MapGet("/exceptions/{id:guid}", async (Guid id, TaxoraDb db, IConfiguration config, CancellationToken ct) =>
        {
            var detail = await (from d in Exceptions(db, PlacementEnabled(config))
                join o in db.Organizations.AsNoTracking() on d.OrganizationId equals o.Id
                where d.Id == id
                select new { d.Id, organization = o.DisplayName, d.FileName, d.ContentType, d.Kind,
                    d.Period, d.Status, d.DocumentDate, d.Supplier, d.Currency, d.GrossAmount, d.VatAmount,
                    d.AnalysisState, d.PostingHintState, d.PostingHintsJson, d.Revision }).SingleOrDefaultAsync(ct);
            var attempt = detail is null || !PlacementEnabled(config) ? null :
                await LearnedPlacementStore.AttemptFor(db, detail.Id, detail.Revision, ct);
            return detail is null ? Results.NotFound() : Results.Ok(new {
                detail.Id,detail.organization,detail.FileName,detail.ContentType,detail.Kind,detail.Period,detail.Status,
                detail.DocumentDate,detail.Supplier,detail.Currency,detail.GrossAmount,detail.VatAmount,detail.AnalysisState,
                detail.PostingHintState,detail.PostingHintsJson,detail.Revision,categoryLabels=ExpenseCategoryPolicy.ManualLabels,
                learnEnabled=PlacementEnabled(config),placementReasons=attempt?.Reasons
            });
        });
        group.MapGet("/exceptions/{id:guid}/original", async (Guid id, HttpContext http, TaxoraDb db,
            IAccountingObjectStore store, IConfiguration config, CancellationToken ct) =>
        {
            var placement = PlacementEnabled(config);
            var doc = await Exceptions(db, placement).SingleOrDefaultAsync(d => d.Id == id, ct);
            if (doc is null) return Results.NotFound();
            if (doc.ContentType is not ("application/pdf" or "image/jpeg" or "image/png" or "image/webp"))
                return Results.StatusCode(415);
            if (!store.IsConfigured) return Results.StatusCode(503);
            var bytes = await store.ReadAsync(doc.ObjectKey, ct);
            if (bytes.LongLength != doc.ByteLength || Convert.ToHexString(SHA256.HashData(bytes)) != doc.Sha256)
                return Results.Problem("Originalets integritet kunde inte verifieras.");
            // Recheck the item is still in the queue after object storage I/O.
            if (!await Exceptions(db, placement).AnyAsync(d => d.Id == id && d.Revision == doc.Revision, ct))
                return Results.Conflict();
            http.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.File(bytes, doc.ContentType, doc.FileName);
        });
    }
    internal static IQueryable<AccountingDocument> Exceptions(TaxoraDb db, bool placement = false)
    {
        // With learned placement, an ordinary document tried at its current revision and left unplaced is also admin work.
        var source = placement ? db.AccountingDocuments.FromSqlRaw("""
            SELECT d.* FROM "AccountingDocuments" d
            WHERE d."AnalysisState"='failed' OR d."PostingHintState"='failed'
               OR (d."Kind"='other' AND d."AnalysisState"='sorted' AND d."Period" IS NULL AND (d."Supplier" IS NULL OR d."GrossAmount" IS NULL))
               OR (d."Kind" IN ('receipt','invoice') AND d."AnalysisState"='sorted' AND d."PostingHintState"='done'
                   AND EXISTS (SELECT 1 FROM "PlacementAttempts" a WHERE a."DocumentId"=d."Id" AND a."DocumentRevision"=d."Revision")
                   AND NOT EXISTS (SELECT 1 FROM "PlacementProposals" p WHERE p."DocumentId"=d."Id"
                       AND p."State" IN ('proposed','needs_payment_answer','accepted')))
            """) : db.AccountingDocuments;
        var common = source.AsNoTracking().Where(d => d.ExcludedAt == null &&
            d.Status == "needs_review" && d.PostingJson == null && d.IncomeStatementJson == null &&
            d.AnalysisState != "manual_akarnet" && d.AnalysisState != "income_review" &&
            d.AnalysisState != "queued" && d.AnalysisState != "processing" &&
            d.PostingHintState != "queued" && d.PostingHintState != "processing");
        return placement ? common : common.Where(d =>
            d.AnalysisState == "failed" || d.PostingHintState == "failed" ||
            (d.Kind=="other" && d.AnalysisState=="sorted" && d.Period==null && (d.Supplier==null||d.GrossAmount==null)));
    }

    internal static bool PlacementEnabled(IConfiguration config) => config.GetValue<bool>(LearnedPlacementStore.Flag);
}
