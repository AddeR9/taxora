namespace Taxora.Api.Accounting;

// Shadow measurement only. A decision here never posts, approves or changes a document.
// It reuses the same assessment as the review flow, so the measured rate reflects the real rules.
public sealed record AutoPostingShadowDecision(string Version, bool WouldPost, string RiskClass,
    IReadOnlyList<string> Reasons);

public static class AutoPostingShadowPolicy
{
    public const string Version = "shadow-v1";

    private static bool PaymentEstablished(string? evidence) => evidence is "card" or "cash" or "bank_transfer";

    public static AutoPostingShadowDecision Evaluate(DocumentAssessmentResult assessment, string? kind,
        string? currency, decimal? gross, string? paymentEvidence, string? discoveryState)
    {
        ArgumentNullException.ThrowIfNull(assessment);
        var reasons = new SortedSet<string>(assessment.ReviewIssues, StringComparer.Ordinal);
        if (kind is not ("receipt" or "invoice")) reasons.Add("unsupported_document_kind");
        if (currency != "SEK") reasons.Add("unsupported_or_missing_currency");
        if (gross is not > 0m) reasons.Add("invalid_gross_amount");
        if (assessment.ClassificationState != "identified") reasons.Add("classification_" + assessment.ClassificationState);
        if (assessment.AccountHint is null) reasons.Add("no_account_rule");
        if (assessment.VatState is not ("stated_amount" or "stated_zero")) reasons.Add("vat_" + assessment.VatState);
        if (!PaymentEstablished(paymentEvidence)) reasons.Add("payment_not_established");
        // A new, ambiguous or unsupported purchase type has no approved accounting rule yet.
        if (discoveryState is "new_category" or "ambiguous" or "insufficient_evidence")
            reasons.Add("expense_type_" + discoveryState);
        var risk = $"{kind ?? "unknown"}/{assessment.CostCategory ?? "unclassified"}/{(PaymentEstablished(paymentEvidence) ? paymentEvidence : "unknown")}";
        return new(Version, reasons.Count == 0, risk, reasons.ToArray());
    }
}
