using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;

namespace Taxora.Api.Accounting;

internal static class ExpenseAliases
{
    internal sealed record Entry(Guid Id,string Name);
    internal sealed record Link(Guid Id,Guid Alias,Guid Target);
    internal static async Task<Entry[]> Types(TaxoraDb db,Guid org,CancellationToken ct) =>
        await db.Database.SqlQuery<Entry>($"""
            SELECT "TypeId" AS "Id",min("Definition"->>'name') AS "Name"
            FROM "CurrentExpenseExamples" WHERE "OrganizationId"={org}
            GROUP BY "TypeId" ORDER BY min("Definition"->>'name')
            """).ToArrayAsync(ct);
    internal static async Task<Link[]> Active(TaxoraDb db,Guid org,CancellationToken ct) =>
        await db.Database.SqlQuery<Link>($"""
            SELECT "Id","Alias","Target" FROM "ExpenseTypeAliases"
            WHERE "OrganizationId"={org} AND "RevokedAt" IS NULL
            """).ToArrayAsync(ct);

    internal static async Task<bool> Merge(TaxoraDb db,Guid org,Guid alias,Guid target,Guid actor,CancellationToken ct)
    {
        if(alias==target || actor==Guid.Empty)return false;
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        // Serialize edits within the tenant. A single-level mapping rules out cycles and chains.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            SELECT "Id" FROM "Organizations" WHERE "Id"={org} FOR UPDATE
            """,ct);
        var types=await Types(db,org,ct);
        if (!types.Any(t=>t.Id==alias) || !types.Any(t=>t.Id==target)) return false;
        if ((await Active(db,org,ct)).Any(x=>x.Alias==alias || x.Target==alias || x.Alias==target)) return false;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "ExpenseTypeAliases" ("Id","OrganizationId","Alias","Target","Actor")
            VALUES ({Guid.NewGuid()},{org},{alias},{target},{actor})
            """,ct);
        await tx.CommitAsync(ct);
        return true;
    }

    internal static async Task<bool> Undo(TaxoraDb db,Guid org,Guid link,Guid actor,CancellationToken ct) =>
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "ExpenseTypeAliases" SET "RevokedAt"=now(),"RevokedBy"={actor}
            WHERE "Id"={link} AND "OrganizationId"={org} AND "RevokedAt" IS NULL
            """,ct)==1;
}
