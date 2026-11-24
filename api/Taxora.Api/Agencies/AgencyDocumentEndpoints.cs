using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Data;

namespace Taxora.Api.Agencies;

public sealed record ReviewAccountingDocument(Guid Revision, bool Confirmed);

public static class AgencyDocumentEndpoints
{
    // The active link and membership are checked inside every document query, including the conditional review write.
    private static IQueryable<AccountingDocument> Visible(TaxoraDb db, Guid uid, Guid org, bool write = false) =>
        db.AccountingDocuments.Where(d => d.OrganizationId == org && d.ExcludedAt == null &&
            db.AgencyClientLinks.Any(l => l.OrganizationId == d.OrganizationId && l.Status == "active" &&
                db.AgencyMembers.Any(m => m.AgencyId == l.AgencyId && m.UserId == uid &&
                    (!write || m.Role == "owner" || m.Role == "admin"))));

    private static Guid? UserId(HttpContext http) =>
        Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    public static void MapAgencyDocumentEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/agencies/organizations/{org:guid}/documents").RequireAuthorization();
        api.MapGet("", async (Guid org, int? page, HttpContext http, TaxoraDb db, CancellationToken ct) =>
        {
            var uid = UserId(http);
            if (uid is null) return Results.Unauthorized();
            if (page is < 0 or > 10000) return Results.BadRequest();
            if (!await db.AgencyClientLinks.AnyAsync(l => l.OrganizationId == org && l.Status == "active" &&
                db.AgencyMembers.Any(m => m.AgencyId == l.AgencyId && m.UserId == uid), ct)) return Results.Forbid();
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await Visible(db, uid.Value, org).AsNoTracking()
                .OrderByDescending(d => d.Period).ThenByDescending(d => d.CreatedAt).ThenBy(d => d.Id)
                .Skip((page ?? 0) * 100).Take(100)
                .Select(d => new { d.Id, d.FileName, d.Kind, d.Period, d.DocumentDate, d.Supplier,
                    d.GrossAmount, d.VatAmount, d.Currency, d.Status, d.AnalysisState, d.Revision, d.ReviewedAt })
                .ToListAsync(ct));
        });

        api.MapGet("/{id:guid}/original", async (Guid org, Guid id, HttpContext http, TaxoraDb db,
            IAccountingObjectStore store, CancellationToken ct) =>
        {
            var uid = UserId(http);
            if (uid is null) return Results.Unauthorized();
            var doc = await Visible(db, uid.Value, org).AsNoTracking().FirstOrDefaultAsync(d => d.Id == id, ct);
            if (doc is null) return Results.NotFound();
            if (!store.IsConfigured) return Results.StatusCode(503);
            var bytes = await store.ReadAsync(doc.ObjectKey, ct);
            if (bytes.LongLength != doc.ByteLength || Convert.ToHexString(SHA256.HashData(bytes)) != doc.Sha256)
                return Results.Problem("Originalets integritet kunde inte verifieras.");
            if (!await Visible(db, uid.Value, org).AnyAsync(d => d.Id == id, ct)) return Results.NotFound();
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.File(bytes, "application/octet-stream", doc.FileName);
        });

        api.MapPost("/{id:guid}/review", async (Guid org, Guid id, ReviewAccountingDocument input,
            HttpContext http, IAntiforgery csrf, TaxoraDb db, CancellationToken ct) =>
        {
            var uid = UserId(http);
            if (uid is null) return Results.Unauthorized();
            if (!await csrf.IsRequestValidAsync(http) || !input.Confirmed) return Results.BadRequest();
            var agency = await db.AgencyClientLinks.Where(l => l.OrganizationId == org && l.Status == "active" &&
                db.AgencyMembers.Any(m => m.AgencyId == l.AgencyId && m.UserId == uid && (m.Role == "owner" || m.Role == "admin")))
                .Select(l => l.AgencyId).FirstOrDefaultAsync(ct);
            if (agency is null) return Results.Forbid();
            var now = DateTimeOffset.UtcNow;
            var next = Guid.NewGuid();
            var count = await Visible(db, uid.Value, org, true)
                .Where(d => d.Id == id && d.Revision == input.Revision && d.Status == "needs_review" && d.Period != null &&
                    (d.AnalysisState == "sorted" || d.AnalysisState == "manual") &&
                    d.DocumentDate != null && d.Supplier != null && d.Supplier != "" && d.Currency != null && d.GrossAmount != null && d.VatAmount != null &&
                    db.AgencyClientLinks.Any(l => l.OrganizationId == org && l.Status == "active" && l.AgencyId == agency &&
                        db.AgencyMembers.Any(m => m.AgencyId == agency && m.UserId == uid && (m.Role == "owner" || m.Role == "admin"))))
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, "reviewed")
                    .SetProperty(d => d.ReviewedAt, (DateTimeOffset?)now)
                    .SetProperty(d => d.ReviewedByUserId, uid).SetProperty(d => d.ReviewedByAgencyId, agency)
                    .SetProperty(d => d.Revision, next), ct);
            return count == 1 ? Results.Ok(new { message = "Underlaget har granskats. Det är inte bokfört." })
                : Results.Conflict(new { message = "Underlaget har ändrats, saknar uppgifter eller kan inte granskas. Uppdatera listan." });
        });
    }
}
