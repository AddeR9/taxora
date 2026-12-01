using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;

namespace Taxora.Api.Accounting;

// Only explicitly curated public names and categories are stored here. No customer evidence.
public sealed class SharedMerchantVersion
{
    public string Alias { get; set; } = "";
    public string Category { get; set; } = "";
    public int Version { get; set; }
    public bool Active { get; set; }
    public Guid ActorId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public static class SharedMerchantKnowledge
{
    internal static async Task<List<SharedMerchantVersion>> Latest(TaxoraDb db, CancellationToken ct) =>
        await db.Database.SqlQueryRaw<SharedMerchantVersion>("""
            SELECT DISTINCT ON ("Alias") "Alias","Category","Version","Active","ActorId","CreatedAt"
            FROM "SharedMerchantVersions" ORDER BY "Alias","Version" DESC
            """).ToListAsync(ct);

    public static async Task<IReadOnlyDictionary<string,string>> Active(TaxoraDb db, CancellationToken ct) =>
        (await Latest(db,ct)).Where(x=>x.Active).ToDictionary(x=>x.Alias,x=>x.Category,StringComparer.Ordinal);
}
