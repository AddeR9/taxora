using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;
using Taxora.Api.Notifications;
using Taxora.Domain.Accounting;
using Taxora.Infrastructure.Persistence.Accounting;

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
    internal static async Task<Dictionary<Guid, Attempt>> Unplaced(TaxoraDb db, CancellationToken ct, Guid? org = null) =>
        (await db.Database.SqlQuery<AttemptRow>($"""
            SELECT a."DocumentId",a."DocumentRevision",a."Reasons" FROM "PlacementAttempts" a
            WHERE (CAST({org} AS uuid) IS NULL OR a."OrganizationId"=CAST({org} AS uuid))
              AND NOT EXISTS (SELECT 1 FROM "PlacementProposals" p WHERE p."DocumentId"=a."DocumentId"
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
            DocumentAssessment.ReadHint(doc)?.PaymentEvidence, match,
            await PaymentAccountFor(db, doc.OrganizationId, DocumentAssessment.ReadHint(doc)?.PaymentEvidence, ct));
        var now = DateTimeOffset.UtcNow;
        if (decision.Proposal is { } p)
        {
            var state = decision.State == PlacementState.Proposed ? "proposed" : "needs_payment_answer";
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            // The revision guard drops the proposal if anyone changed the document meanwhile.
            var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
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
            if (inserted == 1) await NotifyWaiting(db, doc.OrganizationId, doc.UploadedByUserId, ct);
            await tx.CommitAsync(ct);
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
            new PlacementMatch(PlacementMatchState.Matched, knowledge, 1),
            await PaymentAccountFor(db, doc.OrganizationId, DocumentAssessment.ReadHint(doc)?.PaymentEvidence, ct));
        if (decision.Proposal is not { } proposal) return new(Outcome.Blocked, knowledge, decision.Reasons);

        if (created)
            await Insert(db, knowledge, doc.Id, space, vector, ct);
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
        await NotifyWaiting(db, doc.OrganizationId, doc.UploadedByUserId, ct);
        return new(decision.State == PlacementState.Proposed ? Outcome.Proposed : Outcome.NeedsPaymentAnswer, knowledge);
    }

    // Caller owns the transaction. Knowledge only: the source document was completed by admin.
    // Returns the stored knowledge, or Conflict when the phrase already places documents differently.
    internal static async Task<(PlacementKnowledge Knowledge, bool Conflict)> Remember(TaxoraDb db,
        PlacementKnowledge candidate, Guid? sourceDocumentId, string? space, float[]? vector, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Learning requires an explicit transaction.");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({"placement:" + candidate.Phrase.ToUpperInvariant()}))", ct);
        var existing = (await Current(db, ct)).Where(k => k.IsActive &&
            string.Equals(k.Phrase, candidate.Phrase, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (existing.Length > 0)
            return existing.FirstOrDefault(k => k.Category == candidate.Category &&
                k.ExpenseAccount == candidate.ExpenseAccount && k.Vat == candidate.Vat) is { } same
                ? (same, false) : (existing[0], true);
        await Insert(db, candidate, sourceDocumentId, space, vector, ct);
        return (candidate, false);
    }

    private static Task<int> Insert(TaxoraDb db, PlacementKnowledge k, Guid? sourceDocumentId, string? space,
        float[]? vector, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "PlacementKnowledge" ("Id","Version","Label","Phrase","Category","ExpenseAccount","Vat",
                "ApprovedBy","ApprovedAt","SourceDocumentId","Space","Vector")
            VALUES ({k.Id},{k.Version},{k.Label},{k.Phrase},{k.Category},
                {k.ExpenseAccount},{(short)k.Vat},{k.ApprovedBy},{k.ApprovedAt},{sourceDocumentId},
                {(vector == null ? null : space)},CAST({vector} AS real[]))
            """, ct);

    // An agency suggestion is never knowledge until a superadmin approves it.
    internal static Task<int> Suggest(TaxoraDb db, PlacementKnowledge k, Guid agency, Guid documentId, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "PlacementSuggestions" ("Id","AgencyId","DocumentId","Label","Phrase","Category","ExpenseAccount","Vat",
                "SuggestedBy","SuggestedAt","State")
            VALUES ({Guid.NewGuid()},{agency},{documentId},{k.Label},{k.Phrase},{k.Category},{k.ExpenseAccount},{(short)k.Vat},
                {k.ApprovedBy},{k.ApprovedAt},'pending')
            """, ct);

    internal sealed class SuggestionRow
    {
        public Guid Id { get; set; }
        public string Agency { get; set; } = "";
        public Guid? DocumentId { get; set; }
        public string Label { get; set; } = "";
        public string Phrase { get; set; } = "";
        public string Category { get; set; } = "";
        public string ExpenseAccount { get; set; } = "";
        public short Vat { get; set; }
        public DateTimeOffset SuggestedAt { get; set; }
    }

    internal static Task<List<SuggestionRow>> Suggestions(TaxoraDb db, CancellationToken ct) =>
        db.Database.SqlQuery<SuggestionRow>($"""
            SELECT s."Id",a."Name" AS "Agency",s."DocumentId",s."Label",s."Phrase",s."Category",s."ExpenseAccount",s."Vat",s."SuggestedAt"
            FROM "PlacementSuggestions" s JOIN "AccountingAgencies" a ON a."Id"=s."AgencyId"
            WHERE s."State"='pending' ORDER BY s."SuggestedAt",s."Id" LIMIT 200
            """).ToListAsync(ct);

    internal enum SuggestionDecision { Approved, Rejected, NotFound, PhraseConflict, Invalid }

    // Caller owns the transaction. Approval creates knowledge under the superadmin's name.
    internal static async Task<(SuggestionDecision Result, PlacementKnowledge? Knowledge)> Decide(TaxoraDb db, Guid id,
        bool approve, Guid actor, Func<string, Task<(string? Space, float[]? Vector)>> embed, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Deciding requires an explicit transaction.");
        var row = (await db.Database.SqlQuery<SuggestionRow>($"""
            SELECT s."Id",'' AS "Agency",s."DocumentId",s."Label",s."Phrase",s."Category",s."ExpenseAccount",s."Vat",s."SuggestedAt"
            FROM "PlacementSuggestions" s WHERE s."Id"={id} AND s."State"='pending' FOR UPDATE
            """).ToListAsync(ct)).SingleOrDefault();
        if (row is null) return (SuggestionDecision.NotFound, null);
        var now = DateTimeOffset.UtcNow;
        if (!approve)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE "PlacementSuggestions" SET "State"='rejected',"DecidedBy"={actor},"DecidedAt"={now} WHERE "Id"={id}
                """, ct);
            return (SuggestionDecision.Rejected, null);
        }
        var candidate = PlacementKnowledge.Create(Guid.NewGuid(), 1, row.Label, row.Phrase, row.Category, row.ExpenseAccount,
            (PlacementVat)row.Vat, actor, now);
        if (candidate is null) return (SuggestionDecision.Invalid, null);
        var (space, vector) = await embed(candidate.Phrase);
        var (knowledge, conflict) = await Remember(db, candidate, row.DocumentId, space, vector, ct);
        if (conflict) return (SuggestionDecision.PhraseConflict, knowledge);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "PlacementSuggestions" SET "State"='approved',"DecidedBy"={actor},"DecidedAt"={now},"KnowledgeId"={knowledge.Id}
            WHERE "Id"={id}
            """, ct);
        return (SuggestionDecision.Approved, knowledge);
    }

    internal const string WaitingMessage = "Taxora har placerat underlag åt dig. De väntar på ditt godkännande.";

    internal static Task<bool> HasAgency(TaxoraDb db, Guid org, CancellationToken ct) =>
        db.AgencyClientLinks.AnyAsync(l => l.OrganizationId == org && l.Status == "active", ct);

    // Caller owns the transaction. One unread reminder is enough; never one notice per receipt.
    private static async Task NotifyWaiting(TaxoraDb db, Guid org, Guid user, CancellationToken ct)
    {
        if (await HasAgency(db, org, ct) ||
            await db.ReportNotices.AnyAsync(n => n.UserId == user && n.ReadAt == null && n.Message == WaitingMessage, ct))
            return;
        await ReviewCompletionNotifications.AddAsync(db, org, user, WaitingMessage, ct, "placement_ready");
    }

    // The company's own answer; never shared and never inferred from another company.
    internal static async Task<string?> PaymentAccountFor(TaxoraDb db, Guid org, string? evidence, CancellationToken ct) =>
        evidence is not ("card" or "cash" or "bank_transfer") ? null :
        (await db.Database.SqlQuery<string>($"""
            SELECT "PaymentAccount" AS "Value" FROM "PlacementPaymentAnswers"
            WHERE "OrganizationId"={org} AND "PaymentEvidence"={evidence}
            """).ToListAsync(ct)).SingleOrDefault();

    internal static string? AccountForAnswer(string? evidence, string? answer) => (evidence, answer) switch
    {
        ("cash", "business") => "1910",
        ("card" or "bank_transfer", "business") => "1930",
        ("card" or "cash" or "bank_transfer", "private") => "2018",
        _ => null
    };

    internal sealed class OpenProposal
    {
        public Guid Id { get; set; }
        public Guid DocumentId { get; set; }
        public Guid DocumentRevision { get; set; }
        public string State { get; set; } = "";
        public string Source { get; set; } = "";
        public string Category { get; set; } = "";
        public string Label { get; set; } = "";
        public decimal DeductibleVat { get; set; }
        public string? PaymentAccount { get; set; }
    }

    internal static async Task<Dictionary<Guid, OpenProposal>> Open(TaxoraDb db, Guid org, CancellationToken ct) =>
        (await db.Database.SqlQuery<OpenProposal>($"""
            SELECT p."Id",p."DocumentId",p."DocumentRevision",p."State",p."Source",p."Category",k."Label",
                p."DeductibleVat",p."PaymentAccount"
            FROM "PlacementProposals" p
            JOIN "PlacementKnowledge" k ON k."Id"=p."KnowledgeId" AND k."Version"=p."KnowledgeVersion"
            WHERE p."OrganizationId"={org} AND p."State" IN ('proposed','needs_payment_answer')
            """).ToListAsync(ct)).ToDictionary(p => p.DocumentId);

    internal enum Decision { Accepted, Rejected, NotFound, Changed, AgencyDecides, PaymentAnswerRequired, NoLongerValid, Forbidden, PeriodLocked }
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // The customer decides when no agency is linked; otherwise only an owner/admin of the linked agency.
    private static async Task<Decision?> Gate(TaxoraDb db, Guid org, Guid user, Guid? agency, CancellationToken ct) =>
        agency is null
            ? await HasAgency(db, org, ct) ? Decision.AgencyDecides : null
            : await AgencyWriter(db, org, user, agency.Value).AnyAsync(ct) ? null : Decision.Forbidden;

    private static IQueryable<AgencyClientLink> AgencyWriter(TaxoraDb db, Guid org, Guid user, Guid agency) =>
        db.AgencyClientLinks.Where(l => l.OrganizationId == org && l.Status == "active" && l.AgencyId == agency &&
            db.AgencyMembers.Any(m => m.AgencyId == agency && m.UserId == user && (m.Role == "owner" || m.Role == "admin")));

    // Approval of a proposal is a reviewed placement, not a ledger entry.
    internal static async Task<Decision> Accept(TaxoraDb db, Guid org, Guid user, Guid documentId, Guid proposalId,
        Guid revision, string? answer, CancellationToken ct, Guid? agency = null)
    {
        if (await Gate(db, org, user, agency, ct) is { } refused) return refused;
        var proposal = (await Open(db, org, ct)).GetValueOrDefault(documentId);
        if (proposal is null || proposal.Id != proposalId) return Decision.NotFound;
        var doc = await db.AccountingDocuments.AsNoTracking().SingleOrDefaultAsync(d => d.Id == documentId &&
            d.OrganizationId == org && d.Revision == revision && d.ExcludedAt == null &&
            d.Status == "needs_review" && d.PostingJson == null, ct);
        if (doc is null || proposal.DocumentRevision != revision) return Decision.Changed;
        var evidence = DocumentAssessment.ReadHint(doc)?.PaymentEvidence;
        var answered = proposal.PaymentAccount is null ? AccountForAnswer(evidence, answer) : null;
        var account = proposal.PaymentAccount ?? await PaymentAccountFor(db, org, evidence, ct) ?? answered;
        if (account is null) return Decision.PaymentAnswerRequired;

        var stored = await db.Database.SqlQuery<ProposalRow>($"""
            SELECT "KnowledgeId","KnowledgeVersion","ExpenseAccount" FROM "PlacementProposals" WHERE "Id"={proposalId}
            """).SingleAsync(ct);
        var knowledge = (await Current(db, ct)).SingleOrDefault(k => k.Id == stored.KnowledgeId);
        var decision = knowledge is { IsActive: true } && knowledge.Version == stored.KnowledgeVersion
            ? PlacementPolicy.Decide(DocumentAssessment.Input(doc), DocumentAssessment.Today(), evidence,
                new PlacementMatch(PlacementMatchState.Matched, knowledge, 1), account)
            : null;
        if (decision?.Proposal is not { Lines.Count: > 0 } placed || placed.ExpenseAccount != stored.ExpenseAccount ||
            placed.DeductibleVat != proposal.DeductibleVat)
            return Decision.NoLongerValid;

        var now = DateTimeOffset.UtcNow;
        var posting = JsonSerializer.Serialize(new { expenseAccount = placed.ExpenseAccount, paymentAccount = account,
            deductibleVat = placed.DeductibleVat, lines = placed.Lines, approvedBy = user, approvedAt = now,
            agencyId = agency, source = "learned_placement", proposalId, knowledgeId = placed.KnowledgeId,
            knowledgeVersion = placed.KnowledgeVersion }, Json);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var target = db.AccountingDocuments.Where(d => d.Id == documentId && d.OrganizationId == org &&
            d.Revision == revision && d.ExcludedAt == null && d.Status == "needs_review" && d.PostingJson == null);
        // The same agency access is rechecked by the conditional write.
        if (agency is Guid writer)
        {
            var links = AgencyWriter(db, org, user, writer);
            target = target.Where(d => links.Any());
        }
        var changed = await target
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, "reviewed")
                .SetProperty(d => d.ReviewedAt, (DateTimeOffset?)now).SetProperty(d => d.ReviewedByUserId, (Guid?)user)
                .SetProperty(d => d.ReviewedByAgencyId, agency).SetProperty(d => d.PostingJson, posting)
                .SetProperty(d => d.Revision, Guid.NewGuid()), ct);
        if (changed != 1) return Decision.Changed;
        if (await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "PlacementProposals" SET "State"='accepted',"PaymentAccount"={account},"DecidedBy"={user},"DecidedAt"={now}
            WHERE "Id"={proposalId} AND "OrganizationId"={org} AND "State" IN ('proposed','needs_payment_answer')
            """, ct) != 1) return Decision.Changed;
        if ((await DocumentVerificationWriter.ApplyAsync(db, new(org, documentId, doc.Kind, doc.DocumentDate, doc.Supplier,
            proposal.Label, placed.Lines, account, null, user, agency, "learned_placement"), now, ct)).Result ==
            DocumentVerificationWriter.Result.PeriodLocked)
            return Decision.PeriodLocked;
        if (answered is not null)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "PlacementPaymentAnswers" ("OrganizationId","PaymentEvidence","PaymentAccount","AnsweredBy","AnsweredAt")
                VALUES ({org},{evidence},{answered},{user},{now})
                ON CONFLICT ("OrganizationId","PaymentEvidence") DO UPDATE SET "PaymentAccount"=EXCLUDED."PaymentAccount",
                    "AnsweredBy"=EXCLUDED."AnsweredBy","AnsweredAt"=EXCLUDED."AnsweredAt"
                """, ct);
            // The answer applies to every waiting proposal paid the same way in this company.
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE "PlacementProposals" p SET "State"='proposed',"PaymentAccount"={answered}
                FROM "AccountingDocuments" d
                WHERE p."OrganizationId"={org} AND p."State"='needs_payment_answer' AND d."Id"=p."DocumentId"
                  AND d."OrganizationId"={org} AND d."PostingHintsJson"::jsonb->>'paymentEvidence'={evidence}
                """, ct);
        }
        await tx.CommitAsync(ct);
        return Decision.Accepted;
    }

    private sealed class ProposalRow
    {
        public Guid KnowledgeId { get; set; }
        public int KnowledgeVersion { get; set; }
        public string ExpenseAccount { get; set; } = "";
    }

    // "Doesn't match" never removes the document. It goes to admin for this exact revision.
    internal static async Task<Decision> Reject(TaxoraDb db, Guid org, Guid user, Guid documentId, Guid proposalId,
        Guid revision, CancellationToken ct, Guid? agency = null)
    {
        if (await Gate(db, org, user, agency, ct) is { } refused) return refused;
        var now = DateTimeOffset.UtcNow;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var rejected = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "PlacementProposals" p SET "State"='rejected',"DecidedBy"={user},"DecidedAt"={now}
            WHERE p."Id"={proposalId} AND p."DocumentId"={documentId} AND p."OrganizationId"={org}
              AND p."State" IN ('proposed','needs_payment_answer')
              AND EXISTS (SELECT 1 FROM "AccountingDocuments" d WHERE d."Id"=p."DocumentId" AND d."OrganizationId"={org}
                AND d."Revision"={revision} AND d."ExcludedAt" IS NULL AND d."Status"='needs_review' AND d."PostingJson" IS NULL)
            """, ct);
        if (rejected != 1) return Decision.Changed;
        string[] reasons = [agency is null ? "customer_rejected" : "agency_rejected"];
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "PlacementAttempts" ("DocumentId","OrganizationId","DocumentRevision","PolicyVersion","Reasons","AttemptedAt")
            VALUES ({documentId},{org},{revision},{PlacementPolicy.Version},CAST({reasons} AS text[]),{now})
            ON CONFLICT ("DocumentId") DO UPDATE SET "DocumentRevision"=EXCLUDED."DocumentRevision",
                "PolicyVersion"=EXCLUDED."PolicyVersion","Reasons"=EXCLUDED."Reasons","AttemptedAt"=EXCLUDED."AttemptedAt"
            """, ct);
        await tx.CommitAsync(ct);
        return Decision.Rejected;
    }

    // Only ready proposals; anything that needs an answer or has changed is left for the customer.
    internal static async Task<int> AcceptAll(TaxoraDb db, Guid org, Guid user, CancellationToken ct, Guid? agency = null)
    {
        var accepted = 0;
        foreach (var p in (await Open(db, org, ct)).Values.Where(p => p.State == "proposed"))
            if (await Accept(db, org, user, p.DocumentId, p.Id, p.DocumentRevision, null, ct, agency) == Decision.Accepted)
                accepted++;
        return accepted;
    }

    // Labels for a page of review-queue rows across companies; the caller has already scoped access.
    internal static async Task<Dictionary<Guid, string>> OpenLabels(TaxoraDb db, Guid[] documentIds, CancellationToken ct) =>
        documentIds.Length == 0 ? new() : (await db.Database.SqlQuery<LabelRow>($"""
            SELECT p."DocumentId",k."Label" FROM "PlacementProposals" p
            JOIN "PlacementKnowledge" k ON k."Id"=p."KnowledgeId" AND k."Version"=p."KnowledgeVersion"
            JOIN "AccountingDocuments" d ON d."Id"=p."DocumentId" AND d."Revision"=p."DocumentRevision"
            WHERE p."DocumentId" = ANY({documentIds}) AND p."State" IN ('proposed','needs_payment_answer')
            """).ToListAsync(ct)).ToDictionary(r => r.DocumentId, r => r.Label);

    private sealed class LabelRow
    {
        public Guid DocumentId { get; set; }
        public string Label { get; set; } = "";
    }

    internal sealed class HealthRow
    {
        public Guid Id { get; set; }
        public int Version { get; set; }
        public string Label { get; set; } = "";
        public string Phrase { get; set; } = "";
        public string Category { get; set; } = "";
        public string ExpenseAccount { get; set; } = "";
        public short Vat { get; set; }
        public DateTimeOffset ApprovedAt { get; set; }
        public DateTimeOffset? RevokedAt { get; set; }
        public string? RevokeReason { get; set; }
        public long Proposals { get; set; }
        public long Accepted { get; set; }
        public long Rejected { get; set; }
        public long Open { get; set; }
        public long Organizations { get; set; }
        public long RejectingOrganizations { get; set; }
    }

    // Aggregates only. Never returns company names, documents or the source of the knowledge.
    internal static Task<List<HealthRow>> Health(TaxoraDb db, CancellationToken ct) =>
        db.Database.SqlQuery<HealthRow>($"""
            WITH latest AS (SELECT DISTINCT ON ("Id") * FROM "PlacementKnowledge" ORDER BY "Id","Version" DESC)
            SELECT l."Id",l."Version",l."Label",l."Phrase",l."Category",l."ExpenseAccount",l."Vat",l."ApprovedAt",
                l."RevokedAt",l."RevokeReason",
                count(p."Id") FILTER (WHERE p."State"<>'superseded') AS "Proposals",
                count(p."Id") FILTER (WHERE p."State"='accepted') AS "Accepted",
                count(p."Id") FILTER (WHERE p."State"='rejected') AS "Rejected",
                count(p."Id") FILTER (WHERE p."State" IN ('proposed','needs_payment_answer')) AS "Open",
                count(DISTINCT p."OrganizationId") FILTER (WHERE p."State"<>'superseded') AS "Organizations",
                count(DISTINCT p."OrganizationId") FILTER (WHERE p."State"='rejected') AS "RejectingOrganizations"
            FROM latest l LEFT JOIN "PlacementProposals" p ON p."KnowledgeId"=l."Id"
            GROUP BY l."Id",l."Version",l."Label",l."Phrase",l."Category",l."ExpenseAccount",l."Vat",l."ApprovedAt",
                l."RevokedAt",l."RevokeReason"
            ORDER BY l."RevokedAt" IS NOT NULL, l."Label", l."Id"
            """).ToListAsync(ct);

    internal enum Revocation { Revoked, NotFound, Changed }

    // New immutable version. Waiting proposals go back to admin; approved placements stay as approved.
    internal static async Task<(Revocation Result, int Returned)> Revoke(TaxoraDb db, Guid id, int expectedVersion,
        Guid actor, string? reason, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({"placement-knowledge:" + id}))", ct);
        var current = (await Current(db, ct)).SingleOrDefault(k => k.Id == id);
        if (current is null) return (Revocation.NotFound, 0);
        if (current.Version != expectedVersion || !current.IsActive) return (Revocation.Changed, 0);
        var now = DateTimeOffset.UtcNow;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "PlacementKnowledge" ("Id","Version","Label","Phrase","Category","ExpenseAccount","Vat",
                "ApprovedBy","ApprovedAt","SourceDocumentId","Space","Vector","RevokedAt","RevokedBy","RevokeReason")
            SELECT "Id","Version"+1,"Label","Phrase","Category","ExpenseAccount","Vat","ApprovedBy","ApprovedAt",
                "SourceDocumentId","Space","Vector",{now},{actor},{reason}
            FROM "PlacementKnowledge" WHERE "Id"={id} AND "Version"={expectedVersion}
            """, ct);
        string[] reasons = ["knowledge_revoked"];
        // Only documents unchanged since the proposal are routed; a changed document is tried again anyway.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "PlacementAttempts" ("DocumentId","OrganizationId","DocumentRevision","PolicyVersion","Reasons","AttemptedAt")
            SELECT p."DocumentId",p."OrganizationId",p."DocumentRevision",{PlacementPolicy.Version},CAST({reasons} AS text[]),{now}
            FROM "PlacementProposals" p JOIN "AccountingDocuments" d ON d."Id"=p."DocumentId" AND d."Revision"=p."DocumentRevision"
            WHERE p."KnowledgeId"={id} AND p."State" IN ('proposed','needs_payment_answer')
              AND d."ExcludedAt" IS NULL AND d."Status"='needs_review' AND d."PostingJson" IS NULL
            ON CONFLICT ("DocumentId") DO UPDATE SET "DocumentRevision"=EXCLUDED."DocumentRevision",
                "PolicyVersion"=EXCLUDED."PolicyVersion","Reasons"=EXCLUDED."Reasons","AttemptedAt"=EXCLUDED."AttemptedAt"
            """, ct);
        var returned = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "PlacementProposals" SET "State"='superseded'
            WHERE "KnowledgeId"={id} AND "State" IN ('proposed','needs_payment_answer')
            """, ct);
        await tx.CommitAsync(ct);
        return (Revocation.Revoked, returned);
    }
}
