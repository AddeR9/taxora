using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;
using Taxora.Domain.Accounting;

namespace Taxora.Api.Accounting;

// SQL-only storage for learned placement. Knowledge holds admin-written text and treatment,
// never customer data. A proposal only suggests; it never approves, reviews or posts.
internal static class LearnedPlacementStore
{
    internal const string Flag = "AccountingAI:LearnedPlacement";

    internal enum Outcome { Proposed, NeedsPaymentAnswer, PhraseConflict, Blocked }
    internal sealed record Learned(Outcome Outcome, PlacementKnowledge? Knowledge = null,
        IReadOnlyList<string>? Reasons = null);

    private sealed class KnowledgeRow
    {
        public Guid Id { get; set; }
        public int Version { get; set; }
        public string Label { get; set; } = "";
        public string Phrase { get; set; } = "";
        public string Category { get; set; } = "";
        public string ExpenseAccount { get; set; } = "";
        public short Vat { get; set; }
        public Guid ApprovedBy { get; set; }
        public DateTimeOffset ApprovedAt { get; set; }
        public DateTimeOffset? RevokedAt { get; set; }
        public string? Space { get; set; }
        public float[]? Vector { get; set; }
    }

    // Latest version of each knowledge item, including revoked ones so callers can respect revocation.
    internal static async Task<List<PlacementCandidate>> Candidates(TaxoraDb db, CancellationToken ct) =>
        (await db.Database.SqlQuery<KnowledgeRow>($"""
            SELECT DISTINCT ON ("Id") "Id","Version","Label","Phrase","Category","ExpenseAccount","Vat",
                "ApprovedBy","ApprovedAt","RevokedAt","Space","Vector"
            FROM "PlacementKnowledge" ORDER BY "Id","Version" DESC
            """).ToListAsync(ct))
        .Select(r => new PlacementCandidate(new PlacementKnowledge(r.Id, r.Version, r.Label, r.Phrase, r.Category,
            r.ExpenseAccount, (PlacementVat)r.Vat, r.ApprovedBy, r.ApprovedAt, r.RevokedAt), r.Space, r.Vector)).ToList();

    internal static async Task<List<PlacementKnowledge>> Current(TaxoraDb db, CancellationToken ct) =>
        (await Candidates(db, ct)).Select(c => c.Knowledge).ToList();

    internal sealed record Attempt(Guid Revision, string[] Reasons);
    private sealed class AttemptRow
    {
        public Guid DocumentId { get; set; }
        public Guid DocumentRevision { get; set; }
        public string[] Reasons { get; set; } = [];
    }

    // Documents that were tried and not placed, and still have no open or accepted proposal.
    internal static async Task<Dictionary<Guid, Attempt>> Unplaced(TaxoraDb db, CancellationToken ct) =>
        (await db.Database.SqlQuery<AttemptRow>($"""
            SELECT a."DocumentId",a."DocumentRevision",a."Reasons" FROM "PlacementAttempts" a
            WHERE NOT EXISTS (SELECT 1 FROM "PlacementProposals" p WHERE p."DocumentId"=a."DocumentId"
                AND p."State" IN ('proposed','needs_payment_answer','accepted'))
            """).ToListAsync(ct)).ToDictionary(r => r.DocumentId, r => new Attempt(r.DocumentRevision, r.Reasons));

    internal static async Task<Attempt?> AttemptFor(TaxoraDb db, Guid documentId, Guid revision, CancellationToken ct) =>
        (await db.Database.SqlQuery<AttemptRow>($"""
            SELECT a."DocumentId",a."DocumentRevision",a."Reasons" FROM "PlacementAttempts" a
            WHERE a."DocumentId"={documentId} AND a."DocumentRevision"={revision}
              AND NOT EXISTS (SELECT 1 FROM "PlacementProposals" p WHERE p."DocumentId"=a."DocumentId"
                AND p."State" IN ('proposed','needs_payment_answer','accepted'))
            """).ToListAsync(ct)).Select(r => new Attempt(r.DocumentRevision, r.Reasons)).SingleOrDefault();

    // Automatic proposal after analysis. Exact phrase first; the embedding is only requested when needed.
    internal static async Task<PlacementDecision?> Propose(TaxoraDb db, Guid documentId, string? description,
        Func<CancellationToken, Task<(string? Space, float[]? Vector)>> embed, CancellationToken ct)
    {
        var doc = await db.AccountingDocuments.AsNoTracking()
            .SingleOrDefaultAsync(d => d.Id == documentId && d.ExcludedAt == null, ct);
        if (doc is null || doc.Kind is not ("receipt" or "invoice")) return null;
        var candidates = await Candidates(db, ct);
        var match = PlacementMatching.Match(description, null, null, candidates);
        if (match.State == PlacementMatchState.None && description != null && candidates.Any(c => c.Vector != null))
        {
            var (space, vector) = await embed(ct);
            if (vector != null) match = PlacementMatching.Match(description, space, vector, candidates);
        }
        var decision = PlacementPolicy.Decide(DocumentAssessment.Input(doc), DocumentAssessment.Today(),
            DocumentAssessment.ReadHint(doc)?.PaymentEvidence, match, null);
        var now = DateTimeOffset.UtcNow;
        if (decision.Proposal is { } p)
        {
            var state = decision.State == PlacementState.Proposed ? "proposed" : "needs_payment_answer";
            // The revision guard drops the proposal if anyone changed the document meanwhile.
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "PlacementProposals" ("Id","DocumentId","OrganizationId","DocumentRevision","KnowledgeId",
                    "KnowledgeVersion","Source","PolicyVersion","State","Category","ExpenseAccount","DeductibleVat",
                    "PaymentAccount","CreatedAt")
                SELECT {Guid.NewGuid()},{doc.Id},{doc.OrganizationId},{doc.Revision},{p.KnowledgeId},{p.KnowledgeVersion},
                    'knowledge',{decision.Version},{state},{p.Category},{p.ExpenseAccount},{p.DeductibleVat},
                    {p.PaymentAccount},{now}
                WHERE EXISTS (SELECT 1 FROM "AccountingDocuments" d WHERE d."Id"={doc.Id} AND d."Revision"={doc.Revision}
                    AND d."ExcludedAt" IS NULL AND d."Status"='needs_review' AND d."PostingJson" IS NULL)
                ON CONFLICT ("DocumentId") WHERE "State" IN ('proposed','needs_payment_answer') DO NOTHING
                """, ct);
        }
        else
        {
            var reasons = decision.Reasons.ToArray();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "PlacementAttempts" ("DocumentId","OrganizationId","DocumentRevision","PolicyVersion","Reasons","AttemptedAt")
                VALUES ({doc.Id},{doc.OrganizationId},{doc.Revision},{decision.Version},CAST({reasons} AS text[]),{now})
                ON CONFLICT ("DocumentId") DO UPDATE SET "DocumentRevision"=EXCLUDED."DocumentRevision",
                    "PolicyVersion"=EXCLUDED."PolicyVersion","Reasons"=EXCLUDED."Reasons","AttemptedAt"=EXCLUDED."AttemptedAt"
                """, ct);
        }
        return decision;
    }

    // Caller owns the transaction. The document must already hold the admin-verified values.
    internal static async Task<Learned> Learn(TaxoraDb db, AccountingDocument doc, PlacementKnowledge candidate,
        Guid actor, DateTimeOffset now, DateOnly today, CancellationToken ct, string? space = null, float[]? vector = null)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Learning requires an explicit transaction.");
        // Serialize concurrent learning of the same phrase.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({"placement:" + candidate.Phrase.ToUpperInvariant()}))", ct);

        var existing = (await Current(db, ct)).Where(k => k.IsActive &&
            string.Equals(k.Phrase, candidate.Phrase, StringComparison.OrdinalIgnoreCase)).ToArray();
        var knowledge = candidate;
        var created = existing.Length == 0;
        if (!created)
        {
            // The same phrase must never place documents in two different ways.
            var same = existing.FirstOrDefault(k => k.Category == candidate.Category &&
                k.ExpenseAccount == candidate.ExpenseAccount && k.Vat == candidate.Vat);
            if (same is null) return new(Outcome.PhraseConflict, existing[0]);
            knowledge = same;
        }

        var decision = PlacementPolicy.Decide(DocumentAssessment.Input(doc), today,
            DocumentAssessment.ReadHint(doc)?.PaymentEvidence,
            new PlacementMatch(PlacementMatchState.Matched, knowledge, 1), null);
        if (decision.Proposal is not { } proposal) return new(Outcome.Blocked, knowledge, decision.Reasons);

        if (created)
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "PlacementKnowledge" ("Id","Version","Label","Phrase","Category","ExpenseAccount","Vat",
                    "ApprovedBy","ApprovedAt","SourceDocumentId","Space","Vector")
                VALUES ({knowledge.Id},{knowledge.Version},{knowledge.Label},{knowledge.Phrase},{knowledge.Category},
                    {knowledge.ExpenseAccount},{(short)knowledge.Vat},{knowledge.ApprovedBy},{knowledge.ApprovedAt},{doc.Id},
                    {(vector == null ? null : space)},CAST({vector} AS real[]))
                """, ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "PlacementProposals" SET "State"='superseded'
            WHERE "DocumentId"={doc.Id} AND "State" IN ('proposed','needs_payment_answer')
            """, ct);
        var state = decision.State == PlacementState.Proposed ? "proposed" : "needs_payment_answer";
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "PlacementProposals" ("Id","DocumentId","OrganizationId","DocumentRevision","KnowledgeId",
                "KnowledgeVersion","Source","PolicyVersion","State","Category","ExpenseAccount","DeductibleVat",
                "PaymentAccount","CreatedBy","CreatedAt")
            VALUES ({Guid.NewGuid()},{doc.Id},{doc.OrganizationId},{doc.Revision},{proposal.KnowledgeId},
                {proposal.KnowledgeVersion},'admin',{decision.Version},{state},{proposal.Category},
                {proposal.ExpenseAccount},{proposal.DeductibleVat},{proposal.PaymentAccount},{actor},{now})
            """, ct);
        return new(decision.State == PlacementState.Proposed ? Outcome.Proposed : Outcome.NeedsPaymentAnswer, knowledge);
    }
}
