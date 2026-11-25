using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Accounting;
using Taxora.Api.Data;

namespace Taxora.Api.Connections;

// User-supplied reports use the very same MonthlyReport/SourceDocument model
// and calculator as a session export. The storage prefix records provenance;
// it is never evidence of an authenticated external account.
public static class ManualAkarnetImport
{
    public const string Prefix = "manual:";
    public static bool IsManual(SourceDocument doc) =>
        doc.LocalStorageKey.StartsWith(Prefix, StringComparison.Ordinal);
    public static string ObjectKey(Guid org, Guid source) => $"reports/{org:N}/{source:N}";

    public static async Task<IResult> ImportAsync(TaxoraDb db, IAccountingObjectStore store,
        Guid user, Guid org, byte[] bytes, string extension, string sha, CancellationToken ct)
    {
        var xlsx = extension == ".xlsx";
        var signature = xlsx
            ? bytes.AsSpan().StartsWith(new byte[] { 0x50, 0x4b, 0x03, 0x04 })
            : bytes.AsSpan().StartsWith(new byte[] { 0xd0, 0xcf, 0x11, 0xe0, 0xa1, 0xb1, 0x1a, 0xe1 });
        if (!signature) return Results.BadRequest(new { message = "Vi kunde inte läsa Excel-filen. Kontrollera filen och försök igen." });
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Europe/Stockholm").DateTime);
        DateOnly? candidate;
        string? temp = null;
        try
        {
            candidate = AkarnetReportCalculator.InspectManualUpload(bytes, xlsx, today);
            if (candidate is not DateOnly period || period >= new DateOnly(today.Year, today.Month, 1))
                return Results.BadRequest(new { message = "Rapporten måste avse en avslutad månad som kan identifieras från körpassen. Tomma rapporter och rapporter över flera månader behöver kontrolleras separat." });
            temp = Path.Combine(Path.GetTempPath(), "taxora-manual-" + Guid.NewGuid().ToString("N") + extension);
            await File.WriteAllBytesAsync(temp, bytes, ct);
            _ = AkarnetReportCalculator.Calculate(temp, sha);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            return Results.BadRequest(new { message = "Åkarnet-rapporten kunde inte beräknas säkert. Kontrollera originalet och försök igen." });
        }
        finally { if (temp is not null) try { File.Delete(temp); } catch { } }

        var month = candidate!.Value;
        var lower = sha.ToLowerInvariant();
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            if (!await db.OrganizationMembers.AnyAsync(m => m.OrganizationId == org && m.UserId == user &&
                (m.Role == "owner" || m.Role == "admin"), ct)) return Results.Forbid();

            var existing = await (from s in db.SourceDocuments.AsNoTracking()
                join r in db.MonthlyReports.AsNoTracking() on s.MonthlyReportId equals r.Id
                where s.OrganizationId == org && r.OrganizationId == org && s.Sha256.ToLower() == lower
                select new { r.Id, r.Period, s.ValidationStatus }).ToListAsync(ct);
            if (existing.Count != 0)
            {
                var match = existing.FirstOrDefault(r => r.Period == month &&
                    r.ValidationStatus == "pending_review");
                if (match is not null)
                    return Results.Ok(new { reportImported = true, alreadyPresent = true, reportId = match.Id, period = month });
                return Results.Conflict(new { code = "report_period_conflict", message =
                    "Samma Excel-innehåll finns registrerat under en annan period eller status. Kontakta support innan rapporten ändras." });
            }
            if (await db.SyncRuns.AnyAsync(r => r.OrganizationId == org && r.Provider == "akarnet" && r.Period == month &&
                (r.State == "queued" || r.State == "awaiting_login" || r.State == "fetching" || r.State == "validating"), ct))
                return Results.Conflict(new { message = "En hämtning pågår för månaden. Försök igen när den är klar." });

            var report = await db.MonthlyReports.SingleOrDefaultAsync(r => r.OrganizationId == org && r.Period == month && r.Source == "akarnet", ct);
            if (report is not null && (report.SalesPostingJson != null ||
                await db.SourceDocuments.AnyAsync(s => s.OrganizationId == org && s.MonthlyReportId == report.Id, ct)))
                return Results.Conflict(new { code = "report_period_conflict", message =
                    "Det finns redan en annan rapport för denna månad. Den ersätts inte automatiskt; rapporterna måste jämföras först." });

            // Promote a previous unreviewed manual Excel upload on explicit re-upload.
            // Preserve its original and audit history; do not count it twice.
            var legacy = await db.AccountingDocuments.SingleOrDefaultAsync(d => d.OrganizationId == org && d.Sha256.ToLower() == lower, ct);
            if (legacy is not null && (legacy.AnalysisState != "manual_akarnet" ||
                legacy.Status != "needs_review" || legacy.PostingJson != null || legacy.ReviewedAt != null))
                return Results.Conflict(new { message = "Filen finns som ett tidigare granskat eller annat underlag. Kontakta support för att flytta det säkert." });

            var now = DateTimeOffset.UtcNow;
            var run = new SyncRun { OrganizationId = org, Provider = "akarnet", Period = month,
                Trigger = "manual_upload", State = "completed", CreatedAt = now, UpdatedAt = now, FinishedAt = now };
            if (report is null)
            {
                report = new MonthlyReport { OrganizationId = org, UserId = user, Period = month, Source = "akarnet" };
                db.MonthlyReports.Add(report);
            }
            report.Status = "pending_review";
            var doc = new SourceDocument { OrganizationId = org, MonthlyReportId = report.Id, SyncRunId = run.Id,
                FileName = $"akarnet_{month:yyyy-MM}_{run.Id:N}{extension}", Sha256 = lower, ByteLength = bytes.LongLength,
                ValidationStatus = "pending_review", CreatedAt = now };
            doc.LocalStorageKey = $"{Prefix}{org:N}:{doc.Id:N}";
            await store.PutAsync(ObjectKey(org, doc.Id), bytes, xlsx
                ? "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" : "application/vnd.ms-excel", ct);
            db.SyncRuns.Add(run);
            db.SourceDocuments.Add(doc);
            if (legacy is not null && legacy.ExcludedAt == null)
            {
                legacy.ExcludedAt = now;
                legacy.ExcludedByUserId = user;
                legacy.Revision = Guid.NewGuid();
            }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.Ok(new { reportImported = true, alreadyPresent = false, reportId = report.Id, period = month });
        }
        catch (Exception ex) when (ex is DbUpdateException or PostgresException)
        {
            // A simultaneous import/sync must never overwrite another source.
            return Results.Conflict(new { message = "Rapporten kunde inte sparas samtidigt som andra ändringar gjordes. Uppdatera och försök igen." });
        }
    }

    // A fetched copy of an imported report may complete the run but must not
    // replace its source ID (approved postings are bound to that original).
    // Different files require explicit comparison/replacement, not last-writer-wins.
    public static async Task<bool> KeepExistingManualAsync(TaxoraDb db, Guid org, Guid reportId, string sha, CancellationToken ct)
    {
        var sources = await db.SourceDocuments.AsNoTracking().Where(s => s.OrganizationId == org &&
            s.MonthlyReportId == reportId && s.LocalStorageKey.StartsWith(Prefix)).ToListAsync(ct);
        if (sources.Count == 0) return false;
        if (sources.Any(s => string.Equals(s.Sha256, sha, StringComparison.OrdinalIgnoreCase))) return true;
        throw new InvalidDataException("conflicting_manual_report");
    }
}
