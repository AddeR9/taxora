namespace Taxora.Api.Admin;

// Mutually exclusive work buckets; a technical blocker takes priority over an owner question.
public static class AdminWorkRouting
{
    // A repeatable symptom, not a confirmed root cause. Prioritize a specific blocker.
    public static string PrimaryIssue(IReadOnlyCollection<string> issues)
    {
        string[] priority = ["analysis_failed","posting_failed","line_total_mismatch","invalid_line_amount",
            "invalid_line","invalid_description","invalid_nature","invalid_total","too_many_lines","kind_mismatch",
            "missing_hint","missing_lines","allocation_required","missing_period","loan_review","special_classification",
            "invalid_or_missing_vat"];
        return priority.FirstOrDefault(issues.Contains) ?? issues.OrderBy(x => x, StringComparer.Ordinal).FirstOrDefault() ?? "unknown_issue";
    }

    public static string ProblemKey(string? supplier,string kind,string primaryIssue) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(new[] {
                (supplier ?? "").Trim().ToUpperInvariant(),kind,primaryIssue }))));

    public static string Classify(string status, bool hasPosting, string analysisState,
        string? postingState, bool isOrdinary, bool isTest, IReadOnlyCollection<string> issues)
    {
        if (status != "needs_review" || hasPosting || isTest) return "none";
        if (analysisState is "queued" or "processing" || postingState is "queued" or "processing") return "processing";
        if (analysisState == "failed" || postingState == "failed") return "admin_action";
        if (!isOrdinary) return "none";
        if (issues.Any(i => i is "line_total_mismatch" or "invalid_line_amount" or "invalid_line" or
            "invalid_description" or "invalid_nature" or "invalid_total" or "too_many_lines" or "kind_mismatch"))
            return "admin_action";
        if (analysisState == "sorted" && (issues.Contains("missing_hint") ||
            (issues.Contains("missing_lines") && issues.Contains("special_classification"))))
            return "admin_action";
        if (issues.Contains("allocation_required") || issues.Contains("missing_period"))
            return "owner_action";
        if (issues.Contains("loan_review") || issues.Contains("special_classification") || issues.Count > 0)
            return "special_review";
        return "none";
    }
}
