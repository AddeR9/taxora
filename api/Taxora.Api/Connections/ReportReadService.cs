using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;
using Taxora.Api.Accounting;

namespace Taxora.Api.Connections;

public sealed record ReportDetails(string Status, AkarnetSummary? Summary, bool HasFile, Guid? SourceDocumentId = null, bool ManualUpload = false);

// Call only after verifying the caller's access to the report's organization.
// Both portals read the same latest eligible source and the same calculator.
public static class ReportReadService
{
    public static async Task<SourceDocument?> LatestAsync(TaxoraDb db, MonthlyReport report, CancellationToken ct) =>
        await db.SourceDocuments.AsNoTracking()
            .Where(d => d.MonthlyReportId == report.Id && d.OrganizationId == report.OrganizationId &&
                (d.ValidationStatus == "pending_review" || d.ValidationStatus == "verified_empty"))
            .OrderByDescending(d => d.CreatedAt).ThenByDescending(d => d.Id).FirstOrDefaultAsync(ct);

    public static async Task<byte[]?> ReadVerifiedAsync(SourceDocument doc, IWebHostEnvironment env,
        LegacyCloudReportReader legacyReader, IAccountingObjectStore store, CancellationToken ct)
    {
        if (doc.ByteLength <= 0 || doc.ByteLength > 50 * 1024 * 1024 ||
            Path.GetExtension(doc.FileName).ToLowerInvariant() is not (".xls" or ".xlsx")) return null;
        byte[]? bytes;
        if (ManualAkarnetImport.IsManual(doc))
        {
            var key = doc.LocalStorageKey.Split(':');
            if (key.Length != 3 || !Guid.TryParseExact(key[1], "N", out var org) ||
                !Guid.TryParseExact(key[2], "N", out var original) || org != doc.OrganizationId || !store.IsConfigured)
                return null;
            bytes = await store.ReadAsync(ManualAkarnetImport.ObjectKey(doc.OrganizationId, original), ct);
        }
        else if (doc.LocalStorageKey.StartsWith(LegacyReportArchive.Prefix, StringComparison.Ordinal))
        {
            var key = doc.LocalStorageKey.Split(':');
            if (key.Length != 3 || !Guid.TryParseExact(key[1], "N", out var org) ||
                !Guid.TryParseExact(key[2], "N", out var source) || org != doc.OrganizationId ||
                source != doc.Id || !store.IsConfigured) return null;
            bytes = await store.ReadAsync(LegacyReportArchive.ObjectKey(org, source), ct);
        }
        else if (doc.LocalStorageKey.StartsWith("cloud:", StringComparison.Ordinal))
        {
            var key = doc.LocalStorageKey.Split(':');
            if (key.Length != 3 || !Guid.TryParseExact(key[1], "N", out var org) ||
                !Guid.TryParseExact(key[2], "N", out var run) || org != doc.OrganizationId || run != doc.SyncRunId)
                return null;
            bytes = await legacyReader.DownloadReportAsync(org, run, ct);
        }
        else
        {
            if (!env.IsDevelopment()) return null;
            var path = AkarnetReportCalculator.VerifiedPath(env, doc);
            if (path is null || new FileInfo(path).Length != doc.ByteLength) return null;
            bytes = await File.ReadAllBytesAsync(path, ct);
        }
        return bytes is not null && bytes.LongLength == doc.ByteLength &&
            Convert.ToHexString(SHA256.HashData(bytes)).Equals(doc.Sha256, StringComparison.OrdinalIgnoreCase) ? bytes : null;
    }

    public static async Task<ReportDetails> DetailsAsync(TaxoraDb db, MonthlyReport report,
        IWebHostEnvironment env, LegacyCloudReportReader legacyReader, IAccountingObjectStore store, CancellationToken ct)
    {
        var doc = await LatestAsync(db, report, ct);
        if (report.Source != "akarnet") return new(report.Status, null, doc is not null);
        var fallback = report.Status is "failed" or "error" ? report.Status : "pending_review";
        if (doc is null) return new(fallback, null, false);
        string? temp = null;
        try
        {
            var bytes = await ReadVerifiedAsync(doc, env, legacyReader, store, ct);
            if (bytes is null) return new(fallback, null, false);
            temp = Path.Combine(Path.GetTempPath(), "taxora-report-" + Guid.NewGuid().ToString("N") + Path.GetExtension(doc.FileName));
            await File.WriteAllBytesAsync(temp, bytes, ct);
            Array.Clear(bytes);
            if (doc.ValidationStatus == "verified_empty")
                return AkarnetReportCalculator.IsVerifiedEmptyExport(temp, doc.Sha256)
                    ? new("completed_empty", new AkarnetSummary(0,0,0,0,0,0,0), true, doc.Id)
                    : new("pending_review", null, true);
            var summary = AkarnetReportCalculator.Calculate(temp, doc.Sha256,
                ManualAkarnetImport.IsManual(doc) ? report.Period : null);
            return new("verified", summary, true, doc.Id, ManualAkarnetImport.IsManual(doc));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A missing/unreadable export must never be presented as verified.
            return new(fallback, null, false);
        }
        finally { if (temp is not null) try { File.Delete(temp); } catch { } }
    }

    public static async Task<IResult> DownloadAsync(TaxoraDb db, MonthlyReport report, HttpContext http,
        IWebHostEnvironment env, LegacyCloudReportReader legacyReader, IAccountingObjectStore store, Func<Task<bool>> stillAuthorized, CancellationToken ct)
    {
        var doc = await LatestAsync(db, report, ct);
        if (doc is null) return Results.NotFound();
        byte[]? bytes;
        try { bytes = await ReadVerifiedAsync(doc, env, legacyReader, store, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { return Results.StatusCode(503); }
        if (bytes is null || !await stillAuthorized()) return Results.NotFound();
        http.Response.Headers.CacheControl = "no-store, private";
        http.Response.Headers["X-Content-Type-Options"] = "nosniff";
        return Results.File(bytes, Path.GetExtension(doc.FileName).Equals(".xlsx", StringComparison.OrdinalIgnoreCase)
            ? "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" : "application/vnd.ms-excel",
            fileDownloadName: doc.FileName, enableRangeProcessing: false);
    }
}
