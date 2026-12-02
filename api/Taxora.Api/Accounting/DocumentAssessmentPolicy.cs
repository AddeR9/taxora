namespace Taxora.Api.Accounting;

// Facts from the stored document revision, not a second accounting record.
public sealed record DocumentHintFacts(string? Category, string? Account, string? Kind, bool IsTest,
    InvoiceLineAssessment? Lines, bool HasAllocation);
public sealed record DocumentAssessmentInput(string Kind, string Status, string AnalysisState,
    string? PostingHintState, bool HasIncomeStatement, bool HasPosting, bool HasPeriod,
    DateOnly? DocumentDate, string? Supplier, string? Currency, decimal? Gross, decimal? Vat,
    DocumentHintFacts? Hint, bool InvalidHint = false);
public sealed record DocumentAssessmentResult(string? CostCategory, string ClassificationState,
    string VatState, bool LegacyExpenseCandidate, string? AccountHint,
    ExpenseValidationResult? Validation, ExpenseGuidance? Guidance,
    IReadOnlyList<string> ReviewIssues, bool HasPosting, string? SupplierCategorySuggestion = null);

// Pure, read-only policy: classification, structural evidence and posting are
// separate dimensions. Legacy decisions remain compatible during migration.
public static class DocumentAssessmentPolicy
{
    // Review progress is independent of AI's proposed category and cost amount.
    // These display states never grant review or posting permission.
    public static string ReviewState(string status, string analysisState, string? hintState, bool hasPosting) =>
        status == "excluded" ? "excluded" :
        hasPosting ? "posted" :
        status == "reviewed" ? "reviewed" :
        analysisState is ("queued" or "processing") || hintState is ("queued" or "processing") ? "processing" :
        analysisState == "failed" || hintState == "failed" ? "analysis_failed" :
        analysisState == "manual_akarnet" ? "unverified_report" :
        status == "needs_review" ? "needs_review" : "unknown";

    public static DocumentAssessmentResult Evaluate(DocumentAssessmentInput d, DateOnly today)
    {
        var h = d.Hint;
        bool ordinary = d.Kind is ("receipt" or "invoice") && !d.HasIncomeStatement &&
            d.AnalysisState is not ("manual_akarnet" or "income_review");
        bool pending = d.AnalysisState is ("queued" or "processing") ||
            d.PostingHintState is ("queued" or "processing");
        bool failed = d.AnalysisState == "failed" || d.PostingHintState == "failed";
        bool matchingKind = h is not null && h.Kind == d.Kind;
        bool lease = LeaseRules.IsLease(h?.Category, h?.Lines);
        bool hasPrincipal = h?.Lines?.Lines.Any(l => l.Nature == "loan_principal") == true;
        bool reviewedPosting = d.Status == "reviewed" && d.HasPosting;
        string? category = ordinary && matchingKind && h!.Category != "unknown" &&
            (ExpenseCategoryPolicy.IsManualCorrectionCategory(h.Category) || h.Category == "complex")
            ? h.Category : null;
        string classificationState = !ordinary ? "not_applicable" : h?.IsTest == true ? "test_document" :
            pending ? "pending" : failed ? "failed" :
            d.InvalidHint || !matchingKind || category is null ? "unknown" :
            lease || hasPrincipal || category == "complex" ? "special_review" : "identified";

        // A merchant can suggest a broad category, but cannot establish what
        // was bought. Do not overwrite item-based classifications or special cases.
        string? supplierCategorySuggestion = null;
        if (ordinary && d.Status == "needs_review" && !d.HasPosting && d.AnalysisState is ("sorted" or "manual" or "review") &&
            d.PostingHintState is (null or "done") && !d.InvalidHint && !pending && !failed &&
            h?.IsTest != true && !lease && !hasPrincipal && ! (h?.HasAllocation ?? false) &&
            (h is null || (h.Category is (null or "unknown") && h.Account is null)) &&
            h?.Lines?.Lines.Any(l => l.Nature is not ("expense" or "fee" or "rounding" or "unknown")) != true)
        {
            var merchantCategory = BankMerchantKnowledge.CategoryFor(MerchantIdentityPolicy.Normalize(d.Supplier));
            if (merchantCategory is "insurance" or "telephony" or "car_wash" or "tyres" or "inspection" or
                "parking" or "fuel_or_vehicle_purchase" or "service_or_parts" or "charging" or "vehicle_tax_or_fee")
                supplierCategorySuggestion = merchantCategory;
        }

        // Do not change the existing company cost summary or its eligibility
        // gates in this extraction. In particular, a category alone is not a cost.
        bool legacyCandidate = ordinary && d.AnalysisState is not ("queued" or "processing" or "failed") &&
            !d.InvalidHint && h?.IsTest != true && !hasPrincipal &&
            ((lease || h?.Account == "5615") ? reviewedPosting :
                reviewedPosting || (h?.Account is not null && matchingKind));

        string? accountHint = !d.HasPosting && h is { IsTest: false } && matchingKind ? h.Account : null;
        ExpenseValidationResult? validation = ordinary && d.AnalysisState == "sorted" && matchingKind
            ? Validate(d, false, today) : null;
        ExpenseGuidance? guidance = !d.HasPosting && validation is not null
            ? ExpenseReviewGuidance.Build(validation, lease ? null : accountHint, d.Vat) : null;

        // Explicit zero and absent VAT remain distinct. No exemption or
        // deduction is inferred from insurance, a supplier, or a category.
        string vatState = d.Vat is null ? "missing" :
            d.Vat < 0m || d.Vat > 9999999999999999m ||
            decimal.Round(d.Vat.Value, 2) != d.Vat.Value ||
            (d.Gross is decimal gross && d.Vat > gross) ? "invalid" :
            d.Vat == 0m ? "stated_zero" : "stated_amount";

        return new(category, classificationState, vatState, legacyCandidate, accountHint,
            validation, guidance, ReviewIssues(d, today, pending), d.HasPosting, supplierCategorySuggestion);
    }

    private static ExpenseValidationResult Validate(DocumentAssessmentInput d, bool ambiguous, DateOnly today) =>
        ExpenseDocumentValidation.Validate(d.Kind, d.DocumentDate, d.Supplier, d.Currency,
            d.Gross, d.Vat, ambiguous, d.Hint?.IsTest == true, today);

    // Existing admin diagnostics, extracted without changing work routing.
    private static string[] ReviewIssues(DocumentAssessmentInput d, DateOnly today, bool pending)
    {
        var h = d.Hint;
        var issues = new HashSet<string>();
        if (d.AnalysisState == "failed") issues.Add("analysis_failed");
        if (d.PostingHintState == "failed") issues.Add("posting_failed");
        if (pending) { issues.Add("processing"); return issues.ToArray(); }
        if (d.AnalysisState == "manual_akarnet" || d.HasIncomeStatement || d.AnalysisState == "income_review" ||
            d.HasPosting || d.Status == "reviewed") return issues.ToArray();
        if (!d.HasPeriod) issues.Add("missing_period");
        if (h is null) issues.Add("missing_hint");
        else
        {
            if (h.IsTest) issues.Add("test_document");
            if (h.Kind != d.Kind) issues.Add("kind_mismatch");
            if (h.Category is "complex" or "unknown" || h.Account is null) issues.Add("special_classification");
            if (LeaseRules.IsLease(h.Category, h.Lines)) issues.Add("lease_review");
            if (h.Lines is null) issues.Add("missing_lines");
            else
            {
                foreach (var issue in h.Lines.Issues) issues.Add(issue);
                if (d.Gross is decimal gross && InvoiceLineValidation.Assess(h.Lines.Lines.ToArray(), gross) is { } check)
                    foreach (var issue in check.Issues) issues.Add(issue);
                if (InvoiceAllocationRules.NeedsAllocation(h.Lines, h.Category) && !h.HasAllocation)
                    issues.Add("allocation_required");
                if (h.Lines.Lines.Any(l => l.Nature == "loan_principal")) issues.Add("loan_review");
            }
        }
        if (d.Kind is "invoice" or "receipt")
            foreach (var issue in Validate(d, d.AnalysisState == "review", today).Issues) issues.Add(issue);
        return issues.OrderBy(x => x).ToArray();
    }
}
