namespace Taxora.Api.Admin;

// Mutually exclusive work buckets; a technical blocker takes priority over an owner question.
public static class AdminWorkRouting
{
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
