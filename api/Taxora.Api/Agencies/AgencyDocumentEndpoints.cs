using System.Security.Claims;
using System.Globalization;
using System.Text.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Connections;
using Taxora.Api.Data;

namespace Taxora.Api.Agencies;

public sealed record ReviewAccountingDocument(Guid Revision, bool Confirmed, string? Kind, string? Supplier,
    DateOnly? DocumentDate, string? Month, string? Currency, decimal? GrossAmount, decimal? VatAmount);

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

    private static bool ValidAmount(decimal? value) =>
        value is decimal v && v >= -9999999999999999m && v <= 9999999999999999m && decimal.Round(v, 2) == v;

    public static void MapAgencyDocumentEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/agencies/organizations/{org:guid}/documents").RequireAuthorization();
        // Same report service as the customer portal, with active agency authorization instead.
        static IQueryable<MonthlyReport> AgencyReports(TaxoraDb db, Guid uid, Guid org) =>
            db.MonthlyReports.AsNoTracking().Where(r => r.OrganizationId == org &&
                db.AgencyClientLinks.Any(l => l.OrganizationId == org && l.Status == "active" &&
                    db.AgencyMembers.Any(m => m.AgencyId == l.AgencyId && m.UserId == uid)));

        api.MapGet("/reports/{reportId:guid}/details", async (Guid org, Guid reportId, HttpContext http,
            TaxoraDb db, IWebHostEnvironment env, AkarnetCloudBrowserClient browser, CancellationToken ct) =>
        {
            var uid = UserId(http);
            if (uid is null) return Results.Unauthorized();
            var scope = AgencyReports(db, uid.Value, org).Where(r => r.Id == reportId);
            var report = await scope.FirstOrDefaultAsync(ct);
            if (report is null) return Results.NotFound();
            var details = await ReportReadService.DetailsAsync(db, report, env, browser, ct);
            if (!await scope.AnyAsync(ct)) return Results.NotFound();
            http.Response.Headers.CacheControl = "no-store, private";
            return Results.Ok(details);
        });
        api.MapGet("/reports/{reportId:guid}/file", async (Guid org, Guid reportId, HttpContext http,
            TaxoraDb db, IWebHostEnvironment env, AkarnetCloudBrowserClient browser, CancellationToken ct) =>
        {
            var uid = UserId(http);
            if (uid is null) return Results.Unauthorized();
            var scope = AgencyReports(db, uid.Value, org).Where(r => r.Id == reportId);
            var report = await scope.FirstOrDefaultAsync(ct);
            if (report is null) return Results.NotFound();
            return await ReportReadService.DownloadAsync(db, report, http, env, browser, () => scope.AnyAsync(ct), ct);
        });
        api.MapGet("/periods", async (Guid org, HttpContext http, TaxoraDb db, CancellationToken ct) =>
        {
            var uid = UserId(http);
            if (uid is null) return Results.Unauthorized();
            var links = db.AgencyClientLinks.Where(l => l.OrganizationId == org && l.Status == "active" &&
                db.AgencyMembers.Any(m => m.AgencyId == l.AgencyId && m.UserId == uid));
            if (!await links.AnyAsync(ct)) return Results.Forbid();
            // Aggregate across the entire organization, not the currently displayed document page.
            var counts = await Visible(db, uid.Value, org).AsNoTracking()
                .GroupBy(d => d.Period)
                .Select(g => new { Period = g.Key, Total = g.Count(), Reviewed = g.Count(d => d.Status == "reviewed"),
                    Analyzing = g.Count(d => d.AnalysisState == "queued" || d.AnalysisState == "processing") })
                .ToListAsync(ct);
            var reports = await db.MonthlyReports.AsNoTracking()
                .Where(r => r.OrganizationId == org && links.Any())
                .OrderByDescending(r => r.Period).ThenBy(r => r.Source).ThenBy(r => r.Id)
                .Select(r => new { r.Id, r.Period, r.Source, r.Status }).ToListAsync(ct);
            if (!await links.AnyAsync(ct)) return Results.Forbid();
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new { counts, reports });
        });
        api.MapGet("", async (Guid org, int? page, string? month, string? status, HttpContext http, TaxoraDb db, CancellationToken ct) =>
        {
            var uid = UserId(http);
            if (uid is null) return Results.Unauthorized();
            if (page is < 0 or > 10000) return Results.BadRequest();
            if (!await db.AgencyClientLinks.AnyAsync(l => l.OrganizationId == org && l.Status == "active" &&
                db.AgencyMembers.Any(m => m.AgencyId == l.AgencyId && m.UserId == uid), ct)) return Results.Forbid();
            http.Response.Headers.CacheControl = "no-store";
            var query = Visible(db, uid.Value, org).AsNoTracking();
            if (month == "unassigned") query = query.Where(d => d.Period == null);
            else if (!string.IsNullOrEmpty(month))
            {
                if (!DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var requested))
                    return Results.BadRequest();
                query = query.Where(d => d.Period == requested);
            }
            if (status == "pending") query = query.Where(d => d.Status == "needs_review");
            else if (status == "reviewed") query = query.Where(d => d.Status == "reviewed");
            else if (!string.IsNullOrEmpty(status)) return Results.BadRequest();
            return Results.Ok(await query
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
            var supplier = input.Supplier?.Trim();
            var currency = input.Currency?.Trim().ToUpperInvariant();
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Europe/Stockholm").DateTime);
            if (input.Kind is not ("receipt" or "invoice" or "other") ||
                string.IsNullOrWhiteSpace(supplier) || supplier.Length > 250 || supplier.Any(char.IsControl) ||
                currency is not { Length: 3 } || !currency.All(c => c is >= 'A' and <= 'Z') ||
                input.DocumentDate is not DateOnly date || date > today || date.Year < today.Year - 2 ||
                !DateOnly.TryParseExact(input.Month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var period) ||
                period.Year < today.Year - 2 || period > new DateOnly(today.Year, today.Month, 1) ||
                !ValidAmount(input.GrossAmount) || !ValidAmount(input.VatAmount))
                return Results.BadRequest(new { message = "Kontrollera datum, månad, dokumenttyp, leverantör, valuta och belopp. Ange endast moms som framgår av originalet." });
            var gross = input.GrossAmount!.Value;
            var vat = input.VatAmount!.Value;
            if (Math.Abs(vat) > Math.Abs(gross) || (vat != 0 && Math.Sign(vat) != Math.Sign(gross)))
                return Results.BadRequest(new { message = "Momsbeloppet måste stämma med totalbeloppets tecken och storlek." });
            var target = Visible(db, uid.Value, org, true).Where(d => d.Id == id &&
                d.Revision == input.Revision && d.Status == "needs_review" &&
                d.AnalysisState != "queued" && d.AnalysisState != "processing" &&
                db.AgencyClientLinks.Any(l => l.OrganizationId == org && l.Status == "active" && l.AgencyId == agency &&
                    db.AgencyMembers.Any(m => m.AgencyId == agency && m.UserId == uid && (m.Role == "owner" || m.Role == "admin"))));
            var before = await target.AsNoTracking().Select(d => new { d.Kind, d.Period, d.DocumentDate, d.Supplier,
                d.Currency, d.GrossAmount, d.VatAmount, d.AnalysisState, d.AnalysisModel, d.Revision }).FirstOrDefaultAsync(ct);
            if (before is null) return Results.Conflict(new { message = "Underlaget har ändrats eller kan inte granskas. Uppdatera listan." });
            // Revision + active access are rechecked by the same atomic update that writes the audit snapshot.
            var audit = JsonSerializer.Serialize(before);
            var now = DateTimeOffset.UtcNow;
            var next = Guid.NewGuid();
            var count = await target.ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, "reviewed")
                .SetProperty(d => d.Kind, input.Kind!).SetProperty(d => d.Period, (DateOnly?)period)
                .SetProperty(d => d.DocumentDate, (DateOnly?)date).SetProperty(d => d.Supplier, supplier)
                .SetProperty(d => d.Currency, currency).SetProperty(d => d.GrossAmount, (decimal?)gross)
                .SetProperty(d => d.VatAmount, (decimal?)vat)
                .SetProperty(d => d.ReviewBeforeJson, audit)
                .SetProperty(d => d.ReviewedAt, (DateTimeOffset?)now)
                .SetProperty(d => d.ReviewedByUserId, uid).SetProperty(d => d.ReviewedByAgencyId, agency)
                .SetProperty(d => d.Revision, next), ct);
            return count == 1 ? Results.Ok(new { message = "Underlaget har granskats. Det är inte bokfört." })
                : Results.Conflict(new { message = "Underlaget har ändrats, saknar uppgifter eller kan inte granskas. Uppdatera listan." });
        });
    }
}
