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
        IReadOnlyList<DateOnly> periods;
        string? temp = null;
        try
        {
            periods = AkarnetReportCalculator.InspectManualPeriods(bytes, xlsx, today);
            if (periods.Count == 0)
                return Results.BadRequest(new { message = "Rapporten saknar körpass med identifierbar månad. Tomma perioder behöver kontrolleras separat." });
            temp = Path.Combine(Path.GetTempPath(), "taxora-manual-" + Guid.NewGuid().ToString("N") + extension);
            await File.WriteAllBytesAsync(temp, bytes, ct);
            _ = AkarnetReportCalculator.Calculate(temp, sha);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            return Results.BadRequest(new { message = "Åkarnet-rapporten kunde inte beräknas säkert. Kontrollera originalet och försök igen." });
        }
        finally { if (temp is not null) try { File.Delete(temp); } catch { } }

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
            if (existing.Any(r => !periods.Contains(r.Period) || r.ValidationStatus != "pending_review"))
                return Results.Conflict(new { code = "report_period_conflict", message =
                    "Samma Excel-innehåll finns registrerat under en annan period eller status. Kontakta support innan rapporten ändras." });
            var imported = existing.GroupBy(r => r.Period).ToDictionary(g => g.Key, g => g.First().Id);
            var missing = periods.Where(p => !imported.ContainsKey(p)).ToArray();
            if (missing.Length == 0)
                return Results.Ok(new { reportImported = true, alreadyPresent = true,
                    reportId = imported[periods[^1]], period = periods[^1], periods, importedCount = 0 });

            // Preflight every month before writing anything. An overlapping different
            // export blocks the whole import: never silently merge or replace revenue.
            if (await db.SyncRuns.AnyAsync(r => r.OrganizationId == org && r.Provider == "akarnet" && periods.Contains(r.Period) &&
                (r.State == "queued" || r.State == "awaiting_login" || r.State == "fetching" || r.State == "validating"), ct))
                return Results.Conflict(new { message = "En hämtning pågår för en av månaderna. Försök igen när den är klar." });

            var reports = await db.MonthlyReports.Where(r => r.OrganizationId == org &&
                missing.Contains(r.Period) && r.Source == "akarnet").ToDictionaryAsync(r => r.Period, ct);
            var reportIds = reports.Values.Select(r => r.Id).ToArray();
            if (reports.Values.Any(r => r.SalesPostingJson != null) ||
                await db.SourceDocuments.AnyAsync(s => s.OrganizationId == org && reportIds.Contains(s.MonthlyReportId), ct))
                return Results.Conflict(new { code = "report_period_conflict", message =
                    "Minst en månad har redan en annan rapport. Ingen månad importerades; rapporterna måste jämföras först." });

            // Legacy imports may have been classified by AI, manually sorted or excluded.
            // The validated incoming Åkarnet schema and identical content hash identify
            // the old record, not the filename or the old analysis classification.
            // Never move a document with a review/approval history automatically.
            var legacy = await db.AccountingDocuments.SingleOrDefaultAsync(d => d.OrganizationId == org && d.Sha256.ToLower() == lower, ct);
            if (legacy is not null && (legacy.PostingJson != null || legacy.ReviewedAt != null ||
                legacy.ReviewedByAgencyId != null || legacy.ReviewedByUserId != null ||
                legacy.ReviewBeforeJson != null || legacy.ReviewHistoryJson != null ||
                !(legacy.Status == "needs_review" ||
                    (legacy.Status == "excluded" && legacy.ExcludedAt != null))))
                return Results.Conflict(new { code = "legacy_review_conflict", message =
                    "Samma filinnehåll finns som ett tidigare granskat eller konterat underlag. Be byrån kontrollera det innan importen, så att inget räknas dubbelt." });

            var now = DateTimeOffset.UtcNow;
            var originalId = Guid.NewGuid();
            var originalKey = $"{Prefix}{org:N}:{originalId:N}";
            await store.PutAsync(ObjectKey(org, originalId), bytes, xlsx
                ? "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" : "application/vnd.ms-excel", ct);
            foreach (var month in missing)
            {
                var run = new SyncRun { OrganizationId = org, Provider = "akarnet", Period = month,
                    Trigger = "manual_upload", State = "completed", CreatedAt = now, UpdatedAt = now, FinishedAt = now };
                if (!reports.TryGetValue(month, out var report))
                {
                    report = new MonthlyReport { OrganizationId = org, UserId = user, Period = month, Source = "akarnet" };
                    db.MonthlyReports.Add(report);
                }
                report.Status = "pending_review";
                // Each period has its own source ID and approval, but shares the immutable original.
                var doc = new SourceDocument { OrganizationId = org, MonthlyReportId = report.Id, SyncRunId = run.Id,
                    FileName = $"akarnet_original_{periods[0]:yyyy-MM}_{periods[^1]:yyyy-MM}{extension}",
                    Sha256 = lower, ByteLength = bytes.LongLength, ValidationStatus = "pending_review", CreatedAt = now,
                    LocalStorageKey = originalKey };
                db.SyncRuns.Add(run);
                db.SourceDocuments.Add(doc);
                imported[month] = report.Id;
            }
            if (legacy is not null && legacy.ExcludedAt == null)
            {
                legacy.ExcludedAt = now;
                legacy.ExcludedByUserId = user;
                legacy.Status = "excluded";
                legacy.Revision = Guid.NewGuid();
            }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.Ok(new { reportImported = true, alreadyPresent = false,
                reportId = imported[periods[^1]], period = periods[^1], periods, importedCount = missing.Length });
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
