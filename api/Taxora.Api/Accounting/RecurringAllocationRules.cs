namespace Taxora.Api.Accounting;

// Suggestions only. Never copy a decision when the identity is absent or ambiguous.
public static class RecurringAllocationRules
{
    private static string? Key(InvoiceLineReading line)
    {
        if (line.Nature != "expense" || line.SubscriptionSuffix is not { Length: 4 } suffix ||
            !suffix.All(c => c is >= '0' and <= '9') || string.IsNullOrWhiteSpace(line.Description)) return null;
        var description = line.Description.Trim().ToUpperInvariant();
        // Preserve safe matching when the display language changes; exact plan capacity still required.
        var mobile = System.Text.RegularExpressions.Regex.Match(description,
            @"^(?:MOBILE(?: SUBSCRIPTION)?|MOBILABONNEMANG),?\s*(\d+)\s*GB$",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        if (mobile.Success) description = "MOBILABONNEMANG " + mobile.Groups[1].Value + " GB";
        return description + "|" + suffix;
    }

    public static IReadOnlyList<LineAllocation> Suggest(InvoiceLineAssessment current,
        IEnumerable<(InvoiceLineAssessment Lines, InvoiceAllocation Allocation)> history)
    {
        if (!current.Reconciled) return Array.Empty<LineAllocation>();
        var candidates = new Dictionary<string, HashSet<int>>();
        foreach (var (lines, allocation) in history)
        {
            if (!lines.Reconciled || lines.Sum is not decimal gross ||
                InvoiceAllocationRules.Build(lines,gross,allocation.Choices.ToArray(),allocation.UserId,allocation.SavedAt) is null) continue;
            var keys = lines.Lines.Select(Key).ToArray();
            foreach (var choice in allocation.Choices)
            {
                var key = keys[choice.Index];
                if (key is null || keys.Count(k => k == key) != 1) continue;
                if (!candidates.TryGetValue(key,out var percentages)) candidates[key] = percentages = new();
                percentages.Add(choice.BusinessPercent);
            }
        }
        var currentKeys = current.Lines.Select(Key).ToArray();
        return currentKeys.Select((key,index)=>(key,index))
            .Where(x => x.key is not null && currentKeys.Count(k => k == x.key) == 1 &&
                candidates.TryGetValue(x.key,out var p) && p.Count == 1)
            .Select(x => new LineAllocation(x.index,candidates[x.key!].Single())).ToArray();
    }
}
