using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Data;

namespace Taxora.Api.Connections;

// Explicit maintenance command. Run only after disabling all collection writers
// and backing up the database and the original archive. Never deletes originals.
public static class LegacyReportArchive
{
    public const string Prefix = "archive:";
    public static string ObjectKey(Guid org, Guid source) => $"legacy-reports/{org:N}/{source:N}";

    // Read-only inventory: count every source reference, not just the latest report.
    // Unknown formats remain legacy dependencies until investigated.
    public static async Task InventoryAsync(TaxoraDb db, CancellationToken ct)
    {
        var counts = await db.SourceDocuments.AsNoTracking()
            .GroupBy(d => d.LocalStorageKey.StartsWith(ManualAkarnetImport.Prefix) ? "manual" :
                d.LocalStorageKey.StartsWith(Prefix) ? "archive" :
                d.LocalStorageKey.StartsWith("cloud:") ? "cloud" : "other")
            .Select(g => new { Kind = g.Key, Count = g.LongCount() }).ToListAsync(ct);
        long Count(string kind) => counts.FirstOrDefault(c => c.Kind == kind)?.Count ?? 0L;
        var cloud = Count("cloud");
        var other = Count("other");
        Console.WriteLine($"Legacy archive inventory: total={counts.Sum(c => c.Count)}, manual={Count("manual")}, archive={Count("archive")}, cloud={cloud}, other={other}, legacy_remaining={cloud + other}");
    }

    public static async Task RunAsync(TaxoraDb db, IWebHostEnvironment env,
        LegacyCloudReportReader legacyReader, IAccountingObjectStore store, bool apply, CancellationToken ct)
    {
        if (!store.IsConfigured) throw new InvalidOperationException("Report storage is not configured.");
        var ids = await db.SourceDocuments.AsNoTracking()
            .Where(d => !d.LocalStorageKey.StartsWith(ManualAkarnetImport.Prefix) &&
                !d.LocalStorageKey.StartsWith(Prefix))
            .OrderBy(d => d.Id).Select(d => d.Id).ToListAsync(ct);
        var failed = 0;
        var verified = 0;
        foreach (var id in ids)
        {
            byte[]? bytes = null;
            byte[]? copied = null;
            try
            {
                var doc = await db.SourceDocuments.SingleAsync(d => d.Id == id, ct);
                var oldKey = doc.LocalStorageKey;
                if (doc.ByteLength > 25 * 1024 * 1024)
                    throw new InvalidDataException("Archive exceeds object storage read limit.");
                if (!await db.MonthlyReports.AnyAsync(r => r.Id == doc.MonthlyReportId &&
                    r.OrganizationId == doc.OrganizationId, ct))
                    throw new InvalidDataException("Invalid report ownership.");
                bytes = await ReportReadService.ReadVerifiedAsync(doc, env, legacyReader, store, ct);
                if (bytes is null) throw new InvalidDataException("Original unavailable or failed verification.");
                if (apply)
                {
                    var key = ObjectKey(doc.OrganizationId, doc.Id);
                    await store.PutAsync(key, bytes, Path.GetExtension(doc.FileName).Equals(".xlsx", StringComparison.OrdinalIgnoreCase)
                        ? "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" : "application/vnd.ms-excel", ct);
                    copied = await store.ReadAsync(key, ct);
                    if (copied.LongLength != doc.ByteLength ||
                        !Convert.ToHexString(SHA256.HashData(copied)).Equals(doc.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Destination verification failed.");
                    var newKey = $"{Prefix}{doc.OrganizationId:N}:{doc.Id:N}";
                    var updated = await db.SourceDocuments.Where(d => d.Id == id &&
                        d.OrganizationId == doc.OrganizationId && d.LocalStorageKey == oldKey &&
                        d.Sha256 == doc.Sha256 && d.ByteLength == doc.ByteLength)
                        .ExecuteUpdateAsync(s => s.SetProperty(d => d.LocalStorageKey, newKey), ct);
                    if (updated != 1) throw new InvalidOperationException("Source changed during migration.");
                }
                verified++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            {
                failed++;
                Console.Error.WriteLine($"Archive source {id:N} failed: {ex.GetType().Name}");
            }
            finally
            {
                if (bytes is not null) Array.Clear(bytes);
                if (copied is not null) Array.Clear(copied);
                db.ChangeTracker.Clear();
            }
        }
        Console.WriteLine($"Legacy archive: apply={apply}, total={ids.Count}, verified={verified}, failed={failed}");
        if (failed != 0) throw new InvalidOperationException("Archive migration incomplete; keep legacy storage available.");
    }
}
