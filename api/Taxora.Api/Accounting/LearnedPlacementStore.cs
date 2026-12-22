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
    }

    // Latest version of each knowledge item, including revoked ones so callers can respect revocation.
    internal static async Task<List<PlacementKnowledge>> Current(TaxoraDb db, CancellationToken ct) =>
        (await db.Database.SqlQuery<KnowledgeRow>($"""
            SELECT DISTINCT ON ("Id") "Id","Version","Label","Phrase","Category","ExpenseAccount","Vat",
                "ApprovedBy","ApprovedAt","RevokedAt"
            FROM "PlacementKnowledge" ORDER BY "Id","Version" DESC
            """).ToListAsync(ct))
        .Select(r => new PlacementKnowledge(r.Id, r.Version, r.Label, r.Phrase, r.Category, r.ExpenseAccount,
            (PlacementVat)r.Vat, r.ApprovedBy, r.ApprovedAt, r.RevokedAt)).ToList();

    // Caller owns the transaction. The document must already hold the admin-verified values.
    internal static async Task<Learned> Learn(TaxoraDb db, AccountingDocument doc, PlacementKnowledge candidate,
        Guid actor, DateTimeOffset now, DateOnly today, CancellationToken ct)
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
                    "ApprovedBy","ApprovedAt","SourceDocumentId")
                VALUES ({knowledge.Id},{knowledge.Version},{knowledge.Label},{knowledge.Phrase},{knowledge.Category},
                    {knowledge.ExpenseAccount},{(short)knowledge.Vat},{knowledge.ApprovedBy},{knowledge.ApprovedAt},{doc.Id})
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
