using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Data;
using Taxora.Api.Connections;

namespace Taxora.Api.Accounting;

public sealed record AccountingDocumentUpdate(string? Month, string? Kind);

public static class AccountingDocumentEndpoints
{
    private const int MaxBytes = 25 * 1024 * 1024;

    private static async Task<(Guid User, Guid Organization)?> Owner(HttpContext http, TaxoraDb db, CancellationToken ct)
    {
        if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var user)) return null;
        var memberships = await db.OrganizationMembers.AsNoTracking().Where(x => x.UserId == user).Take(2).ToListAsync(ct);
        if (memberships.Count != 1 || memberships[0].Role is not ("owner" or "admin")) return null;
        return (user, memberships[0].OrganizationId);
    }

    private static object Dto(AccountingDocument d) => new
    {
        d.Id, d.FileName, d.ContentType, d.ByteLength, d.Kind, d.Period, d.Status, d.CreatedAt,
        d.AnalysisState, d.DocumentDate, d.Supplier, d.Currency, d.GrossAmount, d.VatAmount, d.ReviewedAt
    };

    private static string? Detect(byte[] b)
    {
        var s = b.AsSpan();
        if (s.StartsWith("%PDF-"u8)) return "application/pdf";
        if (s.StartsWith(new byte[] { 0xff, 0xd8, 0xff })) return "image/jpeg";
        if (s.StartsWith(new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a })) return "image/png";
        if (s.Length >= 12 && s[..4].SequenceEqual("RIFF"u8) && s.Slice(8, 4).SequenceEqual("WEBP"u8)) return "image/webp";
        return null;
    }

    public static void MapAccountingDocumentEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/accounting-documents").RequireAuthorization();

        api.MapGet("", async (int? page, HttpContext http, TaxoraDb db, CancellationToken ct) =>
        {
            if (page is < 0 or > 10000) return Results.BadRequest();
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.Forbid();
            http.Response.Headers.CacheControl = "no-store";
            var docs = await db.AccountingDocuments.AsNoTracking()
                .Where(d => d.OrganizationId == owner.Value.Organization && d.ExcludedAt == null)
                .OrderByDescending(d => d.CreatedAt).ThenBy(d => d.Id).Skip((page ?? 0) * 200).Take(200).ToListAsync(ct);
            return Results.Ok(docs.Select(Dto));
        });

        api.MapPost("", async (HttpContext http, IAntiforgery antiforgery, TaxoraDb db,
            IAccountingObjectStore store, AccountingAnalyzer analyzer, CancellationToken ct) =>
        {
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.Forbid();
            if (!store.IsConfigured) return Results.StatusCode(503);
            if (!http.Request.HasFormContentType) return Results.BadRequest(new { message = "Välj en fil och försök igen." });
            if (!await antiforgery.IsRequestValidAsync(http)) return Results.BadRequest(new { message = "Uppdatera sidan och försök igen." });
            var form = await http.Request.ReadFormAsync(ct);
            if (form.Files.Count != 1) return Results.BadRequest(new { message = "Det gick inte att ladda upp filen. Försök igen." });
            var file = form.Files[0];
            if (file.Length <= 0 || file.Length > MaxBytes) return Results.BadRequest(new { message = "Max 25 MB per fil." });
            var name = Path.GetFileName(file.FileName.Replace('\\', '/'));
            if (string.IsNullOrWhiteSpace(name) || name.Length > 300 || name.Any(char.IsControl)) return Results.BadRequest(new { message = "Ogiltigt filnamn." });
            using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer, ct);
            var bytes = buffer.ToArray();
            if (bytes.Length == 0 || bytes.Length > MaxBytes) return Results.BadRequest();
            var type = Detect(bytes);
            var extension = Path.GetExtension(name).ToLowerInvariant();
            var manualReport = extension is ".xls" or ".xlsx";
            DateOnly? reportPeriod = null;
            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            if (manualReport)
            {
                bool xlsx = extension == ".xlsx";
                bool signature = xlsx
                    ? bytes.AsSpan().StartsWith(new byte[] { 0x50, 0x4b, 0x03, 0x04 })
                    : bytes.AsSpan().StartsWith(new byte[] { 0xd0, 0xcf, 0x11, 0xe0, 0xa1, 0xb1, 0x1a, 0xe1 });
                if (!signature) return Results.BadRequest(new { message = "Vi kunde inte läsa Excel-filen. Kontrollera filen och försök igen." });
                if (await db.SourceDocuments.AsNoTracking().AnyAsync(d => d.OrganizationId == owner.Value.Organization &&
                    d.Sha256.ToUpper() == hash, ct))
                    return Results.Conflict(new { code = "duplicate_document", message = "Rapporten finns redan bland hämtade underlag." });
                try
                {
                    var now = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Europe/Stockholm");
                    reportPeriod = AkarnetReportCalculator.InspectManualUpload(bytes, xlsx, DateOnly.FromDateTime(now.DateTime));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
                {
                    return Results.BadRequest(new { message = "Vi känner inte igen rapporten från Åkarnet. Kontrollera att du har valt rätt fil." });
                }
                type = xlsx ? "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" : "application/vnd.ms-excel";
            }
            if (type is null) return Results.BadRequest(new { message = "PDF, JPEG, PNG, WebP och Åkarnet Excel (XLS/XLSX) stöds." });
            if (await db.AccountingDocuments.AnyAsync(d => d.OrganizationId == owner.Value.Organization && d.Sha256 == hash, ct))
                return Results.Conflict(new { code = "duplicate_document", message = "Underlaget finns redan. Ingen dubblett skapades." });
            var id = Guid.NewGuid();
            var doc = new AccountingDocument
            {
                Id = id, OrganizationId = owner.Value.Organization, UploadedByUserId = owner.Value.User,
                FileName = name, ContentType = type, Sha256 = hash, ByteLength = bytes.Length,
                ObjectKey = $"accounting/{owner.Value.Organization:N}/{id:N}",
                AnalysisState = manualReport ? "manual_akarnet" : analyzer.Enabled ? "queued" : "manual",
                Period = reportPeriod, Supplier = manualReport ? "Åkarnet" : null,
                PostingHintState = manualReport ? "not_applicable" : null, Revision = Guid.NewGuid()
            };
            await store.PutAsync(doc.ObjectKey, bytes, type, ct);
            // On DB failure the immutable object may be orphaned. Reconcile objects out of band;
            // never delete automatically when the DB commit outcome could be ambiguous.
            db.AccountingDocuments.Add(doc);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException e) when (e.InnerException is PostgresException p && p.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                return Results.Conflict(new { code = "duplicate_document", message = "Underlaget finns redan. Ingen dubblett skapades." });
            }
            http.Response.Headers.CacheControl = "no-store";
            return Results.Created($"/api/accounting-documents/{id}/original", Dto(doc));
        }).WithMetadata(new RequestSizeLimitAttribute(MaxBytes + 1024 * 1024)).RequireRateLimiting("profile-update");

        api.MapGet("/{id:guid}/original", async (Guid id, HttpContext http, TaxoraDb db, IAccountingObjectStore store, CancellationToken ct) =>
        {
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.Forbid();
            var doc = await db.AccountingDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id && d.OrganizationId == owner.Value.Organization && d.ExcludedAt == null, ct);
            if (doc is null) return Results.NotFound();
            if (!store.IsConfigured) return Results.StatusCode(503);
            var bytes = await store.ReadAsync(doc.ObjectKey, ct);
            if (bytes.LongLength != doc.ByteLength || Convert.ToHexString(SHA256.HashData(bytes)) != doc.Sha256)
                return Results.Problem("Originalets integritet kunde inte verifieras.");
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.File(bytes, "application/octet-stream", doc.FileName);
        });

        api.MapPut("/{id:guid}", async (Guid id, AccountingDocumentUpdate input, HttpContext http, IAntiforgery antiforgery, TaxoraDb db, CancellationToken ct) =>
        {
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.Forbid();
            if (!await antiforgery.IsRequestValidAsync(http)) return Results.BadRequest(new { message = "Uppdatera sidan och försök igen." });
            if (input.Kind is not ("receipt" or "invoice" or "other")) return Results.BadRequest();
            DateOnly? period = null;
            if (!string.IsNullOrEmpty(input.Month))
            {
                if (!DateOnly.TryParseExact(input.Month + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var parsed))
                    return Results.BadRequest(new { message = "Ogiltig månad." });
                var now = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Europe/Stockholm");
                if (parsed.Year < now.Year - 2 || parsed > new DateOnly(now.Year, now.Month, 1))
                    return Results.BadRequest(new { message = "Månaden är utanför tillgänglig period." });
                period = parsed;
            }
            var count = await db.AccountingDocuments.Where(d => d.Id == id && d.OrganizationId == owner.Value.Organization &&
                d.ExcludedAt == null && d.Status == "needs_review" && d.AnalysisState != "manual_akarnet")
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.Period, period).SetProperty(d => d.Kind, input.Kind!).SetProperty(d => d.AnalysisState, "manual").SetProperty(d => d.Revision, Guid.NewGuid()), ct);
            return count == 1 ? Results.NoContent() : Results.NotFound();
        });

        api.MapDelete("/{id:guid}", async (Guid id, HttpContext http, IAntiforgery antiforgery, TaxoraDb db, CancellationToken ct) =>
        {
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.Forbid();
            if (!await antiforgery.IsRequestValidAsync(http)) return Results.BadRequest();
            var now = DateTimeOffset.UtcNow;
            var count = await db.AccountingDocuments.Where(d => d.Id == id && d.OrganizationId == owner.Value.Organization &&
                d.ExcludedAt == null && d.Status == "needs_review")
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.ExcludedAt, now)
                    .SetProperty(d => d.ExcludedByUserId, owner.Value.User).SetProperty(d => d.Status, "excluded").SetProperty(d => d.Revision, Guid.NewGuid()), ct);
            return count == 1 ? Results.NoContent() : Results.NotFound();
        });
    }
}
