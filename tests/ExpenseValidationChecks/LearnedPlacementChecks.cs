using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Domain.Accounting;

// Pure checks. Knowledge is general, matching never guesses between treatments,
// and a proposal is only produced when the existing review gates are clear.
internal static class LearnedPlacementChecks
{
    internal static void Run()
    {
        static void Check(bool value, string name)
        {
            if (!value) throw new Exception("Learned placement: " + name);
        }
        var admin = Guid.NewGuid();
        var at = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        PlacementKnowledge? Create(string? label = "Drivmedel diesel", string? phrase = "Diesel",
            string? category = "fuel", string? account = "5611", PlacementVat vat = PlacementVat.Deductible,
            int version = 1, Guid? by = null) =>
            PlacementKnowledge.Create(Guid.NewGuid(), version, label, phrase, category, account, vat, by ?? admin, at);

        Check(Create() is { Category: "fuel", ExpenseAccount: "5611", IsActive: true }, "ordinary knowledge");
        Check(Create(phrase: "Diesel 95") is null, "digits in phrase are rejected, not stripped");
        Check(Create(phrase: "Diesel info@example.se") is null, "address in phrase rejected");
        Check(Create(label: "Kund 4711") is null, "label without identifiers");
        Check(Create(category: "unknown", account: null) is null, "unknown category has no treatment");
        Check(Create(category: "complex") is null, "complex documents never become knowledge");
        Check(Create(category: "vehicle_lease", account: "5615") is null, "leasing needs special review");
        Check(Create(account: "5613") is null, "account must follow built-in category");
        Check(Create(label: "Biltvatt", phrase: "Biltvatt", category: "vehicle_wash", account: "5619") is not null,
            "display-only category can get an ordinary account");
        Check(Create(category: "vehicle_wash", account: "5615") is null, "leasing account blocked");
        Check(Create(category: "vehicle_wash", account: "9999") is null, "unknown account blocked");
        Check(Create(label: "Bilforsakring", phrase: "Forsakring", category: "vehicle_insurance", account: "5612") is null,
            "insurance cannot carry deductible VAT");
        Check(Create(label: "Bilforsakring", phrase: "Forsakring", category: "vehicle_insurance", account: "5612",
            vat: PlacementVat.NotDeductible) is not null, "insurance without deduction");
        Check(Create(version: 0) is null && Create(by: Guid.Empty) is null, "version and approver required");

        var fuel = Create()!;
        var repair = Create(label: "Bilservice", phrase: "Service", category: "vehicle_repair", account: "5613")!;
        PlacementCandidate C(PlacementKnowledge k, string? space = null, float[]? vector = null) => new(k, space, vector);
        Check(PlacementMatching.Match("DIESEL", null, null, [C(fuel)]) is { State: PlacementMatchState.Matched, Score: 1d },
            "exact phrase ignores case");
        Check(PlacementMatching.Match(null, null, null, [C(fuel)]).State == PlacementMatchState.None, "no description");
        Check(PlacementMatching.Match("Kaffe", null, null, [C(fuel)]).State == PlacementMatchState.None, "no match");
        float[] a = [1f, 0f], near = [.99f, .14f], far = [0f, 1f];
        Check(PlacementMatching.Match("Tankning", "m/256", a, [C(fuel, "m/256", near)]).Knowledge == fuel, "semantic match");
        Check(PlacementMatching.Match("Tankning", "m/256", a, [C(fuel, "other/256", near)]).State == PlacementMatchState.None,
            "different vector spaces are never compared");
        Check(PlacementMatching.Match("Tankning", "m/256", a, [C(fuel, "m/256", far)]).State == PlacementMatchState.None,
            "below threshold");
        Check(PlacementMatching.Match("Tankning", "m/256", a, [C(fuel, "m/256", a), C(repair, "m/256", near)]).State ==
            PlacementMatchState.Ambiguous, "close candidates with different treatment");
        var fuelTwin = Create(label: "Bensin", phrase: "Bensin")!;
        Check(PlacementMatching.Match("Tankning", "m/256", a, [C(fuel, "m/256", a), C(fuelTwin, "m/256", near)]).State ==
            PlacementMatchState.Matched, "close candidates with the same treatment agree");
        Check(PlacementMatching.Match("Diesel", null, null, [C(fuel with { RevokedAt = at })]).State == PlacementMatchState.None,
            "revoked knowledge is not used");
        Check(PlacementMatching.Match("Diesel", null, null, [C(fuel), C(fuel with { Version = 2, RevokedAt = at })]).State ==
            PlacementMatchState.None, "revoked latest version hides older version");

        var today = new DateOnly(2026, 12, 20);
        var lines = InvoiceLineValidation.Assess([new InvoiceLineReading("Synthetic line", 125m, "expense")], 125m);
        var hint = new DocumentHintFacts("unknown", null, "receipt", false, lines, false);
        var doc = new DocumentAssessmentInput("receipt", "needs_review", "sorted", "done", false, false, true,
            new DateOnly(2026, 12, 1), "Example AB", "SEK", 125m, 25m, hint);
        var matched = new PlacementMatch(PlacementMatchState.Matched, fuel, 1);
        PlacementDecision Decide(DocumentAssessmentInput? d = null, string? payment = "card",
            PlacementMatch? m = null, string? account = "1930") =>
            PlacementPolicy.Decide(d ?? doc, today, payment, m ?? matched, account);

        var proposed = Decide();
        Check(proposed is { State: PlacementState.Proposed, Version: PlacementPolicy.Version } &&
            proposed.Proposal!.Lines.SequenceEqual(new ExpenseDraftLine[] {
                new("5611", 100m, 0m), new("2641", 25m, 0m), new("1930", 0m, 125m) }), "knowledge places unknown receipt");
        Check(Decide(doc with { Hint = hint with { Category = "fuel", Account = "5611" } }).State == PlacementState.Proposed,
            "agreeing AI category");
        var waiting = Decide(account: null);
        Check(waiting is { State: PlacementState.NeedsPaymentAnswer, Proposal: { PaymentAccount: null, DeductibleVat: 25m } } &&
            waiting.Proposal.Lines.Count == 0, "unknown company payment account asks the customer");
        var insurance = Create(label: "Bilforsakring", phrase: "Forsakring", category: "vehicle_insurance", account: "5612",
            vat: PlacementVat.NotDeductible)!;
        var insured = Decide(doc with { Vat = 0m }, m: matched with { Knowledge = insurance });
        Check(insured.State == PlacementState.Proposed && insured.Proposal!.Lines.Count == 2, "no deduction gives two lines");
        var invoice = doc with { Kind = "invoice", Hint = hint with { Kind = "invoice" } };
        foreach (var evidence in new[] { "unpaid_invoice", "unknown", null })
        {
            var unpaid = Decide(invoice, payment: evidence, account: null);
            Check(unpaid is { State: PlacementState.Proposed, Proposal.PaymentAccount: "2440" } &&
                unpaid.Proposal.Lines.SequenceEqual(new ExpenseDraftLine[] { new("5611", 100m, 0m), new("2641", 25m, 0m), new("2440", 0m, 125m) }),
                "invoice without payment proof is placed as unpaid: " + evidence);
        }
        Check(Decide(invoice, payment: "card", account: null).State == PlacementState.NeedsPaymentAnswer, "paid invoice still asks how it was paid");

        var cases = new (string Name, PlacementDecision Decision, string Reason)[]
        {
            ("no knowledge", Decide(m: new(PlacementMatchState.None, null, 0)), "no_knowledge"),
            ("ambiguous", Decide(m: new(PlacementMatchState.Ambiguous, null, .9)), "knowledge_ambiguous"),
            ("revoked", Decide(m: matched with { Knowledge = fuel with { RevokedAt = at } }), "no_knowledge"),
            ("category conflict", Decide(doc with { Hint = hint with { Category = "vehicle_repair", Account = "5613" } }), "category_conflict"),
            ("account conflict", Decide(doc with { Hint = hint with { Category = "fuel", Account = "5613" } }), "account_conflict"),
            ("missing VAT", Decide(doc with { Vat = null }), "vat_missing"),
            ("foreign currency", Decide(doc with { Currency = "EUR" }), "unsupported_or_missing_currency"),
            ("receipt marked unpaid", Decide(payment: "unpaid_invoice"), "payment_not_established"),
            ("receipt with unknown payment", Decide(payment: null), "payment_not_established"),
            ("lease", Decide(doc with { Hint = hint with { Category = "vehicle_lease", Account = "5615" } }), "classification_special_review"),
            ("complex", Decide(doc with { Hint = hint with { Category = "complex" } }), "classification_special_review"),
            ("test document", Decide(doc with { Hint = hint with { IsTest = true } }), "test_document"),
            ("allocation", Decide(doc with { Hint = hint with { HasAllocation = true } }), "allocation_present"),
            ("missing period", Decide(doc with { HasPeriod = false }), "missing_period"),
            ("reviewed", Decide(doc with { Status = "reviewed" }), "already_handled"),
            ("posted", Decide(doc with { HasPosting = true }), "already_handled"),
            ("other kind", Decide(doc with { Kind = "other", Hint = hint with { Kind = "other" } }), "unsupported_document_kind"),
            ("invalid hint", Decide(doc with { InvalidHint = true }), "invalid_hint"),
            ("insurance with VAT", Decide(m: matched with { Knowledge = insurance }), "unexpected_vat"),
            ("unsupported payment account", Decide(account: "9999"), "unsupported_payment_account"),
            ("mixed lines", Decide(doc with { Hint = hint with { Lines = InvoiceLineValidation.Assess(
                [new InvoiceLineReading("Service", 100m, "expense"), new InvoiceLineReading("Hardware", 25m, "asset_installment")], 125m) } }),
                "mixed_lines"),
        };
        foreach (var c in cases)
            Check(c.Decision is { State: PlacementState.NotProposed, Proposal: null } && c.Decision.Reasons.Contains(c.Reason),
                c.Name + " => " + c.Reason);
        PlacementKnowledgeStats Stats(long rejectingOrganizations) => new(10, 5, 3, 2, 6, rejectingOrganizations);
        Check(!PlacementKnowledgeHealth.NeedsReview(Stats(1), true), "one company is not a signal");
        Check(PlacementKnowledgeHealth.NeedsReview(Stats(2), true), "two independent companies flag the knowledge");
        Check(!PlacementKnowledgeHealth.NeedsReview(Stats(5), false), "revoked knowledge is never flagged");
        Console.WriteLine("Learned placement checks passed.");
    }

    // Real PostgreSQL: admin learning writes knowledge once, places only the source company's document,
    // reuses identical knowledge, refuses a conflicting phrase and leaves nothing behind when blocked.
    internal static async Task Database(Taxora.Api.Data.TaxoraDb db, Guid user, Guid org, Guid other)
    {
        static void Check(bool value, string name)
        {
            if (!value) throw new Exception("Learned placement database: " + name);
        }
        var json = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
        var today = new DateOnly(2026, 12, 20);
        var at = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        if (!await db.OrganizationMembers.AnyAsync(m => m.OrganizationId == other && m.UserId == user))
        {
            db.OrganizationMembers.Add(new Taxora.Api.Data.OrganizationMember { OrganizationId = other, UserId = user });
            await db.SaveChangesAsync();
        }
        async Task<Taxora.Api.Data.AccountingDocument> Upload(Guid tenant, decimal? vat = 25m, string category = "fuel")
        {
            var id = Guid.NewGuid();
            var lines = InvoiceLineValidation.Assess([new InvoiceLineReading("Drivmedel", 125m, "expense")], 125m);
            var doc = new Taxora.Api.Data.AccountingDocument {
                Id = id, Revision = Guid.NewGuid(), OrganizationId = tenant, UploadedByUserId = user, Kind = "receipt",
                FileName = "synthetic.pdf", ContentType = "application/pdf", ByteLength = 10, ObjectKey = "placement/" + id,
                Sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(id.ToByteArray())),
                AnalysisState = "sorted", PostingHintState = "done", Status = "needs_review",
                Supplier = "Example AB", Currency = "SEK", GrossAmount = 125m, VatAmount = vat,
                DocumentDate = new DateOnly(2026, 12, 1), Period = new DateOnly(2026, 12, 1),
                PostingHintsJson = System.Text.Json.JsonSerializer.Serialize(new PostingHint(category,
                    ExpenseCategoryPolicy.SuggestedAccount(category), "Manuellt kontrollerad kostnadstyp", "card",
                    "support-manual-v1", "receipt", false, lines), json)
            };
            db.AccountingDocuments.Add(doc);
            await db.SaveChangesAsync();
            return doc;
        }
        PlacementKnowledge Knowledge(string category = "fuel") => PlacementKnowledge.Create(Guid.NewGuid(), 1,
            "Drivmedel diesel", "Diesel fixture", category, ExpenseCategoryPolicy.SuggestedAccount(category),
            PlacementVat.Deductible, user, at)!;
        async Task<LearnedPlacementStore.Learned> Learn(Taxora.Api.Data.AccountingDocument doc, PlacementKnowledge k,
            string? space = null, float[]? vector = null)
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var result = await LearnedPlacementStore.Learn(db, doc, k, user, at, today, default, space, vector);
            if (result.Outcome is LearnedPlacementStore.Outcome.Proposed or LearnedPlacementStore.Outcome.NeedsPaymentAnswer)
                await tx.CommitAsync();
            return result;
        }
        Task<int> Count(string sql) => db.Database.SqlQueryRaw<int>(sql).SingleAsync();
        var phraseRows = """SELECT count(*)::int AS "Value" FROM "PlacementKnowledge" WHERE upper("Phrase")='DIESEL FIXTURE'""";

        var first = await Upload(org);
        var learned = await Learn(first, Knowledge());
        Check(learned.Outcome == LearnedPlacementStore.Outcome.NeedsPaymentAnswer, "unknown company payment account asks the customer");
        Check(await Count(phraseRows) == 1, "knowledge stored once");
        Check(await Count($"""SELECT count(*)::int AS "Value" FROM "PlacementProposals" WHERE "DocumentId"='{first.Id}' AND "State"='needs_payment_answer' AND "Source"='admin' AND "OrganizationId"='{org}'""") == 1,
            "proposal only for the source company");
        Check(await Count($"""SELECT count(*)::int AS "Value" FROM "PlacementProposals" WHERE "OrganizationId"='{other}'""") == 0,
            "no proposal for another company");

        var second = await Upload(other);
        var reused = await Learn(second, Knowledge());
        Check(reused.Outcome == LearnedPlacementStore.Outcome.NeedsPaymentAnswer && reused.Knowledge!.Id == learned.Knowledge!.Id &&
            await Count(phraseRows) == 1, "identical treatment reuses knowledge");
        var conflict = await Learn(await Upload(org, category: "vehicle_repair"), Knowledge("vehicle_repair"));
        Check(conflict.Outcome == LearnedPlacementStore.Outcome.PhraseConflict && await Count(phraseRows) == 1,
            "same phrase can never place differently");

        var blocked = await Upload(org, vat: null);
        Check((await Learn(blocked, Knowledge() with { Phrase = "Blocked fixture" })) is
            { Outcome: LearnedPlacementStore.Outcome.Blocked } b && b.Reasons!.Contains("vat_missing"), "missing VAT blocks");
        Check(await Count("""SELECT count(*)::int AS "Value" FROM "PlacementKnowledge" WHERE "Phrase"='Blocked fixture'""") == 0 &&
            await Count($"""SELECT count(*)::int AS "Value" FROM "PlacementProposals" WHERE "DocumentId"='{blocked.Id}'""") == 0,
            "blocked learning leaves nothing behind");

        await Learn(first, Knowledge());
        Check(await Count($"""SELECT count(*)::int AS "Value" FROM "PlacementProposals" WHERE "DocumentId"='{first.Id}' AND "State" IN ('proposed','needs_payment_answer')""") == 1 &&
            await Count($"""SELECT count(*)::int AS "Value" FROM "PlacementProposals" WHERE "DocumentId"='{first.Id}' AND "State"='superseded'""") == 1,
            "relearning supersedes the open proposal");
        Check(await db.AccountingDocuments.AsNoTracking().CountAsync(d => d.Id == first.Id && d.Status == "needs_review" &&
            d.ReviewedAt == null && d.PostingJson == null) == 1, "a proposal never reviews or posts the document");

        // Automatic matching: knowledge learned from one company places a similar document at another.
        Task<(string?, float[]?)> NoEmbedding(CancellationToken _) => throw new Exception("embedding requested for exact match");
        bool InAdminQueue(Guid id) => Taxora.Api.Admin.AdminEndpoints.Exceptions(db, true).Any(d => d.Id == id);
        var elsewhere = await Upload(other, category: "unknown");
        var auto = await LearnedPlacementStore.Propose(db, elsewhere.Id, "DIESEL FIXTURE", NoEmbedding, default);
        Check(auto is { State: PlacementState.NeedsPaymentAnswer } &&
            await Count($"""SELECT count(*)::int AS "Value" FROM "PlacementProposals" WHERE "DocumentId"='{elsewhere.Id}' AND "Source"='knowledge' AND "OrganizationId"='{other}' AND "Category"='fuel'""") == 1,
            "exact phrase places another company's document");
        Check(!InAdminQueue(elsewhere.Id), "placed document is not admin work");
        await LearnedPlacementStore.Propose(db, elsewhere.Id, "DIESEL FIXTURE", NoEmbedding, default);
        Check(await Count($"""SELECT count(*)::int AS "Value" FROM "PlacementProposals" WHERE "DocumentId"='{elsewhere.Id}'""") == 1,
            "repeated proposal is idempotent");

        var unknown = await Upload(other, category: "unknown");
        var none = await LearnedPlacementStore.Propose(db, unknown.Id, "Kaffe och bulle",
            _ => Task.FromResult<(string?, float[]?)>((null, null)), default);
        Check(none is { State: PlacementState.NotProposed } && none.Reasons.Contains("no_knowledge") &&
            (await LearnedPlacementStore.AttemptFor(db, unknown.Id, unknown.Revision, default))?.Reasons.Contains("no_knowledge") == true,
            "unplaced document records why");
        Check(InAdminQueue(unknown.Id), "unplaced document becomes admin work");
        await db.AccountingDocuments.Where(d => d.Id == unknown.Id).ExecuteUpdateAsync(s => s.SetProperty(d => d.Revision, Guid.NewGuid()));
        Check(!InAdminQueue(unknown.Id), "a changed document leaves the admin queue until tried again");

        var vector = new float[256]; vector[3] = 1;
        await Learn(await Upload(org), Knowledge() with { Phrase = "Vector fixture" }, "fixture/256", vector);
        var similar = await Upload(other, category: "unknown");
        var embedded = 0;
        var semantic = await LearnedPlacementStore.Propose(db, similar.Id, "Tankstation", _ =>
        {
            embedded++;
            return Task.FromResult<(string?, float[]?)>(("fixture/256", vector));
        }, default);
        Check(semantic?.Proposal?.Category == "fuel" && embedded == 1, "semantic match requests one embedding");

        // Customer decisions. The payment question is asked once per company and payment method.
        var accepted = LearnedPlacementStore.Decision.Accepted;
        async Task<LearnedPlacementStore.Decision> Accept(Taxora.Api.Data.AccountingDocument d, string? payment = null, Guid? revision = null)
        {
            var open = (await LearnedPlacementStore.Open(db, d.OrganizationId, default))[d.Id];
            return await LearnedPlacementStore.Accept(db, d.OrganizationId, user, d.Id, open.Id, revision ?? d.Revision, payment, default);
        }
        Check(await Accept(elsewhere) == LearnedPlacementStore.Decision.PaymentAnswerRequired, "unknown payment is asked");
        Check(await Accept(similar, "business", Guid.NewGuid()) == LearnedPlacementStore.Decision.Changed, "stale revision refused");
        Check(await Accept(elsewhere, "business") == accepted, "accepted with answer");
        var approved = await db.AccountingDocuments.AsNoTracking().SingleAsync(d => d.Id == elsewhere.Id);
        Check(approved is { Status: "reviewed", ReviewedByAgencyId: null } && approved.ReviewedByUserId == user &&
            approved.PostingJson!.Contains("\"learned_placement\"") && approved.PostingJson.Contains("\"1930\""),
            "acceptance is a reviewed placement with the company's payment account");
        Check((await LearnedPlacementStore.Open(db, other, default))[similar.Id] is { State: "proposed", PaymentAccount: "1930" },
            "one answer readies other waiting proposals paid the same way");
        Check(await LearnedPlacementStore.PaymentAccountFor(db, org, "card", default) is null, "answer is never shared with another company");

        var later = await Upload(other, category: "unknown");
        Check(await LearnedPlacementStore.Propose(db, later.Id, "Diesel fixture", NoEmbedding, default) is { State: PlacementState.Proposed },
            "stored answer is reused for new documents");
        Check(await LearnedPlacementStore.Reject(db, other, user, later.Id,
            (await LearnedPlacementStore.Open(db, other, default))[later.Id].Id, later.Revision, default) == LearnedPlacementStore.Decision.Rejected &&
            InAdminQueue(later.Id) &&
            (await LearnedPlacementStore.AttemptFor(db, later.Id, later.Revision, default))?.Reasons.Contains("customer_rejected") == true,
            "doesn't match sends the document to admin without removing it");
        Check(await db.AccountingDocuments.AsNoTracking().CountAsync(d => d.Id == later.Id && d.ExcludedAt == null && d.Status == "needs_review") == 1,
            "rejected document is kept");
        // The admin-placed and the semantically matched card receipts both became ready after the single answer.
        Check(await LearnedPlacementStore.AcceptAll(db, other, user, default) == 2, "accept all takes ready proposals");
        Check(await db.ReportNotices.CountAsync(n => n.UserId == user && n.ReadAt == null && n.Message == LearnedPlacementStore.WaitingMessage) == 1,
            "one unread waiting notice, never one per document");

        var agencyFirm = new Taxora.Api.Data.AccountingAgency { Name = "Fixture Redovisning", OrganizationNumber = "000000-0000" };
        db.AccountingAgencies.Add(agencyFirm);
        db.AgencyMembers.Add(new Taxora.Api.Data.AgencyMember { AgencyId = agencyFirm.Id, UserId = user, Role = "owner" });
        var link = new Taxora.Api.Data.AgencyClientLink { OrganizationId = org, CustomerUserId = user, AgencyId = agencyFirm.Id,
            Status = "active", ActivatedAt = at };
        db.AgencyClientLinks.Add(link);
        await db.SaveChangesAsync();
        var firstNow = await db.AccountingDocuments.AsNoTracking().SingleAsync(d => d.Id == first.Id);
        Check(await Accept(firstNow, "business") == LearnedPlacementStore.Decision.AgencyDecides,
            "a linked agency decides instead of the customer");
        var firstProposal = (await LearnedPlacementStore.Open(db, org, default))[first.Id].Id;
        Check(await LearnedPlacementStore.Accept(db, org, Guid.NewGuid(), first.Id, firstProposal, firstNow.Revision,
            "business", default, agencyFirm.Id) == LearnedPlacementStore.Decision.Forbidden, "only the agency's own writers decide");
        Check(await LearnedPlacementStore.Accept(db, org, user, first.Id, firstProposal, firstNow.Revision,
            "business", default, agencyFirm.Id) == accepted, "agency writer accepts with the company's payment answer");
        var byAgency = await db.AccountingDocuments.AsNoTracking().SingleAsync(d => d.Id == first.Id);
        Check(byAgency.ReviewedByAgencyId == agencyFirm.Id && byAgency.PostingJson!.Contains(agencyFirm.Id.ToString()),
            "agency approval is attributed to the agency");
        var agencyDoc = await Upload(org, category: "unknown");
        Check(await LearnedPlacementStore.Propose(db, agencyDoc.Id, "Diesel fixture", NoEmbedding, default) is { State: PlacementState.Proposed },
            "the answer given by the agency is reused for that company");
        Check(await LearnedPlacementStore.Reject(db, org, user, agencyDoc.Id,
            (await LearnedPlacementStore.Open(db, org, default))[agencyDoc.Id].Id, agencyDoc.Revision, default, agencyFirm.Id) ==
            LearnedPlacementStore.Decision.Rejected &&
            (await LearnedPlacementStore.AttemptFor(db, agencyDoc.Id, agencyDoc.Revision, default))?.Reasons.Contains("agency_rejected") == true,
            "agency rejection routes the document to admin");
        Check(await db.ReportNotices.CountAsync(n => n.UserId == user && n.Message == LearnedPlacementStore.WaitingMessage) == 1,
            "no customer notice while an agency decides");
        link.Status = "revoked";
        await db.SaveChangesAsync();

        // Health and revocation: aggregate counts, waiting proposals back to admin, approved ones kept.
        var health = (await LearnedPlacementStore.Health(db, default)).Single(h => h.Id == learned.Knowledge!.Id);
        Check(health.Accepted >= 3 && health.Rejected >= 2 && health.RejectingOrganizations == 2,
            "health counts decisions and distinct rejecting companies");
        Check(PlacementKnowledgeHealth.NeedsReview(new(health.Proposals, health.Accepted, health.Rejected, health.Open,
            health.Organizations, health.RejectingOrganizations), true), "two rejecting companies flag the knowledge");
        var waiting = await Upload(other, category: "unknown");
        await LearnedPlacementStore.Propose(db, waiting.Id, "Diesel fixture", NoEmbedding, default);
        Check((await LearnedPlacementStore.Revoke(db, health.Id, health.Version + 1, user, null, default)).Result ==
            LearnedPlacementStore.Revocation.Changed, "stale version is refused");
        var revoked = await LearnedPlacementStore.Revoke(db, health.Id, health.Version, user, "Fixture", default);
        Check(revoked is { Result: LearnedPlacementStore.Revocation.Revoked, Returned: 1 }, "waiting proposal is returned");
        Check(InAdminQueue(waiting.Id) &&
            (await LearnedPlacementStore.AttemptFor(db, waiting.Id, waiting.Revision, default))?.Reasons.Contains("knowledge_revoked") == true,
            "returned document is admin work with the reason");
        Check(await db.AccountingDocuments.AsNoTracking().CountAsync(d => d.Id == elsewhere.Id && d.Status == "reviewed") == 1,
            "approved placements stay approved");
        Check((await LearnedPlacementStore.Revoke(db, health.Id, health.Version + 1, user, null, default)).Result ==
            LearnedPlacementStore.Revocation.Changed, "cannot revoke twice");
        var afterRevoke = await Upload(other, category: "unknown");
        Check(await LearnedPlacementStore.Propose(db, afterRevoke.Id, "Diesel fixture",
            _ => Task.FromResult<(string?, float[]?)>((null, null)), default) is { State: PlacementState.NotProposed },
            "revoked knowledge no longer places documents");
        Check((await LearnedPlacementStore.Health(db, default)).Single(h => h.Id == health.Id) is { RevokedAt: not null, RevokeReason: "Fixture" },
            "revocation is recorded as a new version");
        Console.WriteLine("Learned placement PostgreSQL checks passed.");
    }
}
