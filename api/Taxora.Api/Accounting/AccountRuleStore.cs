using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;
using System.Text.Json;

namespace Taxora.Api.Accounting;

internal static class AccountRuleStore
{
    internal const string Flag = "AccountingAI:AccountRules";
    internal sealed record Row(Guid Id, Guid? Org, string? Company, string TypeKey, string Name, int Version,
        string Fingerprint,string Support,string State,string? Account,string? Source,string? Url,DateOnly? Start,DateOnly? End);
    internal sealed record ActionInput(Guid Id,string Action,string Source,string? Url,DateOnly? Start,DateOnly? End);
    internal sealed record Consent(Guid Id,bool Enabled);

    internal static Task<List<Row>> Rows(TaxoraDb db,CancellationToken ct) =>
        db.Database.SqlQueryRaw<Row>("""
            SELECT d."Id",d."Org",o."DisplayName" AS "Company",d."TypeKey",d."Name",d."Version",
                d."Fingerprint",d."Support"::text AS "Support",a."Account",a."Source",a."Url",a."Start",a."End",
                CASE WHEN r."Id" IS NOT NULL THEN 'revoked' WHEN a."Approved" THEN 'approved'
                WHEN a."Id" IS NOT NULL THEN 'rejected' ELSE 'draft' END AS "State"
            FROM "AccountRuleDrafts" d LEFT JOIN "Organizations" o ON o."Id"=d."Org"
            LEFT JOIN "AccountRuleDecisions" a ON a."Id"=d."Id"
            LEFT JOIN "AccountRuleRevocations" r ON r."Id"=d."Id"
            WHERE (a."Approved" AND r."Id" IS NULL) OR NOT EXISTS (
                SELECT FROM "AccountRuleDrafts" n WHERE n."Org" IS NOT DISTINCT FROM d."Org"
                AND n."TypeKey"=d."TypeKey" AND n."Version">d."Version")
            ORDER BY d."At" DESC,d."Name"
            """).ToListAsync(ct);

    internal static async Task<bool> Change(TaxoraDb db,Guid actor,ActionInput input,CancellationToken ct)
    {
        if (actor==Guid.Empty) return false;
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        await db.Database.ExecuteSqlRawAsync("""LOCK TABLE "AccountRuleDrafts" IN SHARE ROW EXCLUSIVE MODE""",ct);
        var rows = await Rows(db,ct);
        var current = rows.SingleOrDefault(x=>x.Id==input.Id);
        if (input.Action=="refresh")
        {
            foreach (var c in await AccountRuleLearning.Collect(db,ct))
            {
                var version = rows.Where(x=>x.Org==c.Org && x.TypeKey==c.Key).Select(x=>x.Version).DefaultIfEmpty().Max()+1;
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO "AccountRuleDrafts" ("Id","Org","TypeKey","Name","Version","Support","Fingerprint","By")
                    VALUES ({Guid.NewGuid()},{c.Org},{c.Key},{c.Name},{version},CAST({c.Support} AS jsonb),{c.Fingerprint},{actor})
                    ON CONFLICT DO NOTHING
                    """,ct);
            }
        }
        else
        {
            if (current==null || string.IsNullOrWhiteSpace(input.Source) || input.Source.Length>600) return false;
            if (input.Action=="revoke" && current.State=="approved")
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO "AccountRuleRevocations" ("Id","By","Reason") VALUES ({input.Id},{actor},{input.Source})
                    """,ct);
            else if (current.State=="draft" && input.Action is "approve" or "reject")
            {
                var approve = input.Action=="approve";
                string? account=null;
                if (approve)
                {
                    if (input.Start is not DateOnly start || input.End is not DateOnly end || start>=end ||
                        input.Url is not {Length: <= 1000} || !Uri.TryCreate(input.Url,UriKind.Absolute,out var uri) ||
                        uri.Scheme!="https" || uri.UserInfo.Length!=0 ||
                        rows.Any(r=>r.Org==current.Org && r.TypeKey==current.TypeKey && r.State=="approved" &&
                            r.Start<end && start<r.End)) return false;
                    var candidate=(await AccountRuleLearning.Collect(db,ct)).SingleOrDefault(c=>
                        c.Org==current.Org && c.Key==current.TypeKey && c.Fingerprint==current.Fingerprint);
                    if (candidate==null) return false;
                    using var support=JsonDocument.Parse(candidate.Support);
                    var accounts=support.RootElement.GetProperty("counts").EnumerateObject().ToArray();
                    if (accounts.Length!=1) return false;
                    account=accounts[0].Name;
                }
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO "AccountRuleDecisions" ("Id","Approved","Account","Start","End","Source","Url","By")
                    VALUES ({input.Id},{approve},{account},{input.Start},{input.End},{input.Source},{input.Url},{actor})
                    """,ct);
            }
            else return false;
        }
        await tx.CommitAsync(ct);
        return true;
    }

    internal static Task<Consent?> Latest(TaxoraDb db,Guid org,CancellationToken ct) =>
        db.Database.SqlQuery<Consent>($"""
            SELECT "Id","Enabled" FROM "AccountRuleConsent" WHERE "Org"={org} ORDER BY "Seq" DESC LIMIT 1
            """).SingleOrDefaultAsync(ct);

    internal static async Task<AccountResolution> Resolve(TaxoraDb db,Guid org,string key,DateOnly date,CancellationToken ct)
    {
        var consent=await Latest(db,org,ct);
        var rules=await db.Database.SqlQuery<AccountingRule>($"""
            SELECT * FROM "ActiveAccountRules" WHERE "TypeKey"={key} AND ("Org"={org} OR "Org" IS NULL)
            """).ToListAsync(ct);
        return AccountRuleResolver.Resolve(org,key,date,consent is {Enabled:true} ? consent.Id : null,rules);
    }
}
