using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;

namespace Taxora.Api.Accounting;

// Only independently authored and reviewed public terms can leave the review boundary.
// Never copy a private category definition, example, vector, user or document ID.
internal static class SharedExpensePatterns
{
    internal sealed record Nomination(string Candidate,int Companies);
    internal sealed record Pattern(Guid Id,string Label,string Phrase);

    internal static async Task<bool> Publish(TaxoraDb db,Guid actor,string candidate,string label,string phrase,
        CancellationToken ct)
    {
        if (actor == Guid.Empty || ExpenseDiscovery.Label(label) != label || ExpenseDiscovery.Label(phrase) != phrase ||
            string.IsNullOrWhiteSpace(label) || string.IsNullOrWhiteSpace(phrase)) return false;
        return await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "ReviewedExpensePatterns" ("Id","Candidate","Label","Phrase","ReviewedBy")
            SELECT {Guid.NewGuid()},"Candidate",{label},{phrase},{actor}
            FROM "ExpensePatternNominations" WHERE "Candidate"={candidate}
            ON CONFLICT DO NOTHING
            """,ct)==1;
    }

    internal static async Task<bool> Revoke(TaxoraDb db,Guid actor,Guid id,CancellationToken ct) =>
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "ReviewedExpensePatterns" SET "RevokedAt"=now(),"RevokedBy"={actor}
            WHERE "Id"={id} AND "RevokedAt" IS NULL
            """,ct)==1;

    internal static async Task<TypeDecision> Fallback(TaxoraDb db,TypeDecision local,string text,CancellationToken ct)
    {
        if (local.State!="new_category") return local;
        var pattern=await db.Database.SqlQuery<Pattern>($"""
            SELECT "Id","Label","Phrase" FROM "ReviewedExpensePatterns"
            WHERE "RevokedAt" IS NULL AND lower("Phrase")=lower({text})
            """).SingleOrDefaultAsync(ct);
        if(pattern==null)return local;
        var type=new LocalExpenseType(pattern.Id,pattern.Label,null,pattern.Phrase);
        return new("matched",[new TypeHit(pattern.Id,type,1,"shared")]);
    }
}
