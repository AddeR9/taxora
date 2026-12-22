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

        var cases = new (string Name, PlacementDecision Decision, string Reason)[]
        {
            ("no knowledge", Decide(m: new(PlacementMatchState.None, null, 0)), "no_knowledge"),
            ("ambiguous", Decide(m: new(PlacementMatchState.Ambiguous, null, .9)), "knowledge_ambiguous"),
            ("revoked", Decide(m: matched with { Knowledge = fuel with { RevokedAt = at } }), "no_knowledge"),
            ("category conflict", Decide(doc with { Hint = hint with { Category = "vehicle_repair", Account = "5613" } }), "category_conflict"),
            ("account conflict", Decide(doc with { Hint = hint with { Category = "fuel", Account = "5613" } }), "account_conflict"),
            ("missing VAT", Decide(doc with { Vat = null }), "vat_missing"),
            ("foreign currency", Decide(doc with { Currency = "EUR" }), "unsupported_or_missing_currency"),
            ("unpaid invoice", Decide(payment: "unpaid_invoice"), "payment_not_established"),
            ("unknown payment", Decide(payment: null), "payment_not_established"),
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
        Console.WriteLine("Learned placement checks passed.");
    }
}
