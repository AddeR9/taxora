using Taxora.Api.Accounting;

namespace Taxora.Domain.Accounting;

public enum PlacementVat { Deductible = 1, NotDeductible = 2 }

// General treatment learned from one admin-approved document. Holds no customer data:
// label and phrase are written by the admin, never copied from the original.
public sealed record PlacementKnowledge(Guid Id, int Version, string Label, string Phrase, string Category,
    string ExpenseAccount, PlacementVat Vat, Guid ApprovedBy, DateTimeOffset ApprovedAt,
    DateTimeOffset? RevokedAt = null)
{
    private static readonly string[] NoVatCategories = ["vehicle_insurance", "vehicle_tax_or_fee", "congestion_tax"];

    public bool IsActive => RevokedAt is null;

    public static bool HasNoVat(string category) => NoVatCategories.Contains(category);

    public static PlacementKnowledge? Create(Guid id, int version, string? label, string? phrase,
        string? category, string? account, PlacementVat vat, Guid approvedBy, DateTimeOffset approvedAt)
    {
        if (id == Guid.Empty || version < 1 || approvedBy == Guid.Empty || approvedAt == default ||
            !Enum.IsDefined(vat) || ExpenseDiscovery.Label(label) is not string cleanLabel)
            return null;
        // Reject rather than silently strip digits, addresses or identifiers from the phrase.
        if (ExpenseDiscovery.SafeText(phrase) is not string cleanPhrase || cleanPhrase != ExpenseDiscovery.Clean(phrase))
            return null;
        if (category is null or "unknown" or "vehicle_lease" || !ExpenseCategoryPolicy.IsManualCorrectionCategory(category))
            return null;
        var suggested = ExpenseCategoryPolicy.SuggestedAccount(category);
        if (!ExpensePostingPolicy.IsExpenseAccount(account) || account == "5615" ||
            (suggested is not null && account != suggested))
            return null;
        if (HasNoVat(category) && vat != PlacementVat.NotDeductible) return null;
        return new(id, version, cleanLabel, cleanPhrase, category, account!, vat, approvedBy, approvedAt);
    }
}

public sealed record PlacementKnowledgeStats(long Proposals, long Accepted, long Rejected, long Open,
    long Organizations, long RejectingOrganizations);

// A signal for admin, never an automatic revocation. One company may reject for its own reasons.
public static class PlacementKnowledgeHealth
{
    public const int FlagAfterRejectingOrganizations = 2;

    public static bool NeedsReview(PlacementKnowledgeStats stats, bool active) =>
        active && stats.RejectingOrganizations >= FlagAfterRejectingOrganizations;
}

public sealed record PlacementCandidate(PlacementKnowledge Knowledge, string? Space, float[]? Vector);
public enum PlacementMatchState { None, Matched, Ambiguous }
public sealed record PlacementMatch(PlacementMatchState State, PlacementKnowledge? Knowledge, double Score);

public static class PlacementMatching
{
    // Provisional cutoffs shared with expense discovery. Calibrate before broad activation.
    public const double MinScore = .78;
    public const double Margin = .06;

    public static PlacementMatch Match(string? description, string? space, float[]? vector,
        IEnumerable<PlacementCandidate> candidates)
    {
        if (ExpenseDiscovery.SafeText(description) is not string text) return new(PlacementMatchState.None, null, 0);
        // A revoked latest version hides older versions of the same knowledge.
        var hits = candidates.GroupBy(c => c.Knowledge.Id).Select(g => g.MaxBy(c => c.Knowledge.Version)!)
            .Where(c => c.Knowledge.IsActive)
            .Select(c => (c.Knowledge, Score: string.Equals(c.Knowledge.Phrase, text, StringComparison.OrdinalIgnoreCase)
                ? 1d : space != null && c.Space == space ? ExpenseDiscovery.Cosine(vector, c.Vector) : 0d))
            .Where(h => h.Score >= MinScore)
            .OrderByDescending(h => h.Score).ThenBy(h => h.Knowledge.Id).ToArray();
        if (hits.Length == 0) return new(PlacementMatchState.None, null, 0);
        var top = hits[0];
        // Close runners-up only conflict when they would place the document differently.
        var conflict = hits.Skip(1).Any(h => top.Score - h.Score < Margin && !SameTreatment(top.Knowledge, h.Knowledge));
        return conflict ? new(PlacementMatchState.Ambiguous, null, top.Score)
            : new(PlacementMatchState.Matched, top.Knowledge, top.Score);
    }

    private static bool SameTreatment(PlacementKnowledge a, PlacementKnowledge b) =>
        a.Category == b.Category && a.ExpenseAccount == b.ExpenseAccount && a.Vat == b.Vat;
}

public enum PlacementState { Proposed, NeedsPaymentAnswer, NotProposed }
public sealed record PlacementProposal(Guid KnowledgeId, int KnowledgeVersion, string Label, string Category,
    string ExpenseAccount, decimal DeductibleVat, string? PaymentAccount, IReadOnlyList<ExpenseDraftLine> Lines);
public sealed record PlacementDecision(string Version, PlacementState State, IReadOnlyList<string> Reasons,
    PlacementProposal? Proposal);

// A proposal is never an approval or a ledger entry. The customer or linked agency decides.
// The payment account is company-specific and therefore never part of shared knowledge.
public static class PlacementPolicy
{
    public const string Version = "placement-v1";

    public static PlacementDecision Decide(DocumentAssessmentInput document, DateOnly today,
        string? paymentEvidence, PlacementMatch match, string? companyPaymentAccount)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(match);
        if (match.State != PlacementMatchState.Matched || match.Knowledge is not { IsActive: true } k)
            return NotProposed([match.State == PlacementMatchState.Ambiguous ? "knowledge_ambiguous" : "no_knowledge"]);

        var assessment = DocumentAssessmentPolicy.Evaluate(document, today);
        var reasons = new SortedSet<string>(StringComparer.Ordinal);
        // Knowledge supplies the category, so only the missing-classification issue is lifted.
        foreach (var issue in assessment.ReviewIssues)
            if (issue != "special_classification") reasons.Add(issue);
        if (document.Status != "needs_review" || document.HasPosting) reasons.Add("already_handled");
        if (document.InvalidHint) reasons.Add("invalid_hint");
        if (assessment.ClassificationState is not ("identified" or "unknown"))
            reasons.Add("classification_" + assessment.ClassificationState);
        if (document.Kind is not ("receipt" or "invoice")) reasons.Add("unsupported_document_kind");
        if (document.Currency != "SEK") reasons.Add("unsupported_or_missing_currency");
        if (document.Gross is not > 0m) reasons.Add("invalid_gross_amount");
        if (assessment.VatState is not ("stated_amount" or "stated_zero")) reasons.Add("vat_" + assessment.VatState);

        var hint = document.Hint;
        if (hint?.Category is string category && category != "unknown" && category != k.Category)
            reasons.Add("category_conflict");
        if (hint?.Account is string account && account != k.ExpenseAccount) reasons.Add("account_conflict");
        if (hint?.HasAllocation == true) reasons.Add("allocation_present");
        if (hint?.Lines?.Lines.Any(l => l.Nature is not ("expense" or "fee" or "rounding") || l.SubscriptionSuffix != null) == true)
            reasons.Add("mixed_lines");
        if (PlacementKnowledge.HasNoVat(k.Category) && document.Vat > 0m) reasons.Add("unexpected_vat");
        // An invoice without proof of payment is placed as unpaid; the customer confirms payment later.
        var unpaidInvoice = document.Kind == "invoice" && paymentEvidence is not ("card" or "cash" or "bank_transfer");
        if (!unpaidInvoice && paymentEvidence is not ("card" or "cash" or "bank_transfer")) reasons.Add("payment_not_established");
        var payment = unpaidInvoice ? "2440" : companyPaymentAccount;
        if (payment != null && !ExpensePostingPolicy.IsPreviewPaymentAccount(payment))
            reasons.Add("unsupported_payment_account");
        if (reasons.Count > 0) return NotProposed(reasons.ToArray());

        var deductible = k.Vat == PlacementVat.Deductible ? document.Vat!.Value : 0m;
        PlacementProposal Proposal(string? account, IReadOnlyList<ExpenseDraftLine> lines) =>
            new(k.Id, k.Version, k.Label, k.Category, k.ExpenseAccount, deductible, account, lines);
        if (payment is null)
            return new(Version, PlacementState.NeedsPaymentAnswer, [], Proposal(null, []));
        var built = ExpensePostingPolicy.BuildLines(document.Gross!.Value, document.Vat!.Value,
            k.ExpenseAccount, payment, deductible);
        return built.Count == 0 ? NotProposed(["unbalanced"])
            : new(Version, PlacementState.Proposed, [], Proposal(payment, built));
    }

    private static PlacementDecision NotProposed(string[] reasons) =>
        new(Version, PlacementState.NotProposed, Array.AsReadOnly(reasons), null);
}
