using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;

namespace Taxora.Api.Accounting;

// Shadow mode: record what automatic posting would have decided, then compare with what a
// human finally approved. This never posts or changes a document and is off unless configured.
internal static class AutoPostingShadow
{
    internal const string Flag = "AccountingAI:AutoPostingShadow";

    internal static async Task Record(TaxoraDb db, Guid documentId, string? model, CancellationToken ct, bool rulesEnabled = false)
    {
        var doc = await db.AccountingDocuments.AsNoTracking().SingleOrDefaultAsync(d => d.Id == documentId, ct);
        if (doc == null || doc.ExcludedAt != null) return;
        var hint = DocumentAssessment.ReadHint(doc);
        // Only the first analysis, before any human correction, describes what the system knew.
        var memory = ExpenseMemory.Read(doc.PostingHintsJson);
        var discovery = memory is { History.Length: 0 } data ? data.Decision.State : null;
        var assessment = DocumentAssessment.Evaluate(doc);
        AccountResolution? resolution = null;
        if (rulesEnabled && assessment.AccountHint == null && !assessment.HasPosting &&
            doc.DocumentDate is DateOnly date && hint is { IsTestDocument:false } &&
            hint.DocumentKind == doc.Kind && assessment.ClassificationState is "identified" or "unknown")
        {
            var key = discovery == "matched" && memory!.Decision.Candidates.FirstOrDefault() is { Scope:"local" } hit
                ? "local:" + hit.Type.Id
                : memory == null && assessment.CostCategory != null ? "builtin:" + assessment.CostCategory : null;
            if (key != null)
                resolution = await AccountRuleStore.Resolve(db,doc.OrganizationId,key,date,ct);
            if (resolution?.Rule is {} rule)
                assessment = assessment with { AccountHint = rule.Account };
        }
        var account = resolution?.Rule?.Account ?? hint?.ExpenseAccount;
        string? source = resolution?.Rule != null ? "rule" : account != null ? "hint" : null;
        var decision = AutoPostingShadowPolicy.Evaluate(assessment, doc.Kind, doc.Currency,
            doc.GrossAmount, hint?.PaymentEvidence, discovery);
        var reasons = decision.Reasons.ToArray();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "AutoPostingShadow"
                ("DocumentId","OrganizationId","DocumentRevision","PolicyVersion","WouldPost","RiskClass","Reasons",
                 "Kind","Currency","GrossAmount","VatAmount","Period","ExpenseAccount","ModelName",
                 "AccountSource","AccountRuleRevisionId","AccountConsentId")
            VALUES ({doc.Id},{doc.OrganizationId},{doc.Revision},{decision.Version},{decision.WouldPost},
                {decision.RiskClass},CAST({reasons} AS text[]),{doc.Kind},{doc.Currency},{doc.GrossAmount},
                {doc.VatAmount},{doc.Period},{account},{model},{source},{resolution?.Rule?.Id},{resolution?.ConsentId})
            ON CONFLICT ("DocumentId") DO NOTHING
            """, ct);
    }

    // "Unchanged" compares the first AI result with the final approved values. A reviewer who confirms a
    // prefilled form also counts as unchanged, so this is an optimistic bound on correctness.
    private const string Joined = """
        WITH j AS (
            SELECT s."RiskClass",s."WouldPost",s."Reasons",
                   d."Status"='reviewed' AND d."PostingJson" IS NOT NULL AS approved,
                   (d."Kind" IS NOT DISTINCT FROM s."Kind" AND d."Currency" IS NOT DISTINCT FROM s."Currency"
                    AND d."GrossAmount" IS NOT DISTINCT FROM s."GrossAmount" AND d."VatAmount" IS NOT DISTINCT FROM s."VatAmount"
                    AND d."Period" IS NOT DISTINCT FROM s."Period"
                    AND (CASE WHEN d."PostingJson" IS NOT NULL THEN d."PostingJson"::jsonb ->> 'expenseAccount' END)
                        IS NOT DISTINCT FROM s."ExpenseAccount") AS unchanged
            FROM "AutoPostingShadow" s
            JOIN "AccountingDocuments" d ON d."Id"=s."DocumentId" AND d."OrganizationId"=s."OrganizationId"
            WHERE d."ExcludedAt" IS NULL AND s."PolicyVersion"=
        """ + "'" + AutoPostingShadowPolicy.Version + "')\n";

    internal static async Task<object> Report(TaxoraDb db, CancellationToken ct)
    {
        var classes = await db.Database.SqlQueryRaw<ClassRow>(Joined + """
            SELECT "RiskClass","WouldPost",count(*) AS "Total",
                   count(*) FILTER (WHERE approved) AS "Approved",
                   count(*) FILTER (WHERE approved AND unchanged) AS "Unchanged"
            FROM j GROUP BY "RiskClass","WouldPost" ORDER BY "RiskClass","WouldPost" DESC
            """).ToListAsync(ct);
        var reasons = await db.Database.SqlQueryRaw<ReasonRow>(Joined + """
            SELECT r AS "Reason",count(*) AS "Total",
                   count(*) FILTER (WHERE approved) AS "Approved",
                   count(*) FILTER (WHERE approved AND unchanged) AS "Unchanged"
            FROM j, unnest("Reasons") AS r WHERE NOT "WouldPost" GROUP BY r ORDER BY count(*) DESC
            """).ToListAsync(ct);
        long wouldPost = classes.Where(x => x.WouldPost).Sum(x => x.Total);
        return new {
            policy = AutoPostingShadowPolicy.Version,
            evaluated = classes.Sum(x => x.Total),
            wouldPost,
            // For decisions that would have been automatic: how often did the approved result differ?
            classes = classes.Select(x => new {
                x.RiskClass, x.WouldPost, x.Total, x.Approved, changed = x.Approved - x.Unchanged,
                changedRate = x.Approved == 0 ? (double?)null : (double)(x.Approved - x.Unchanged) / x.Approved,
                changedUpper95 = WilsonUpper(x.Approved - x.Unchanged, x.Approved)
            }),
            // For decisions sent to review: how many were approved with no change (missed automation).
            reviewReasons = reasons.Select(x => new { x.Reason, x.Total, x.Approved, unchanged = x.Unchanged }),
            caveat = "Unchanged includes reviewers who confirmed prefilled values. Intervals assume independent documents."
        };
    }

    internal static double? WilsonUpper(long hits, long n)
    {
        if (n <= 0) return null;
        const double z = 1.96;
        var p = (double)hits / n;
        var z2 = z * z;
        var centre = p + z2 / (2 * n);
        var margin = z * Math.Sqrt(p * (1 - p) / n + z2 / (4.0 * n * n));
        return Math.Min(1, (centre + margin) / (1 + z2 / n));
    }

    private sealed class ClassRow
    {
        public string RiskClass { get; set; } = "";
        public bool WouldPost { get; set; }
        public long Total { get; set; }
        public long Approved { get; set; }
        public long Unchanged { get; set; }
    }

    private sealed class ReasonRow
    {
        public string Reason { get; set; } = "";
        public long Total { get; set; }
        public long Approved { get; set; }
        public long Unchanged { get; set; }
    }
}
