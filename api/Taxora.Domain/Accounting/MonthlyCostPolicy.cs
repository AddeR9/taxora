namespace Taxora.Api.Accounting;

// Monthly document outlays, not journal totals or bank payments.
public sealed record MonthlyCostDocument(Guid Id, Guid Revision, string AnalysisState, string Status,
    string? Supplier, DateOnly? DocumentDate, decimal? Gross, string? Currency,
    bool HasIncomeStatement, DocumentCostResult Cost);
public sealed record MonthlyCostSummary(decimal? Total, int Included, int Omitted, int Unclassified, bool Incomplete);

public static class MonthlyCostPolicy
{
    private const decimal MaximumCents = 9007199254740991m;
    private static bool Safe(decimal cents) => Math.Abs(cents) <= MaximumCents && decimal.Truncate(cents) == cents;

    private static (string Supplier, DateOnly Date, decimal Gross, string Currency)? Fingerprint(MonthlyCostDocument d) =>
        !string.IsNullOrWhiteSpace(d.Supplier) && d.DocumentDate is DateOnly date &&
        d.Gross is decimal gross && !string.IsNullOrEmpty(d.Currency)
            ? (d.Supplier.Trim().ToLowerInvariant(), date, gross, d.Currency) : null;

    public static MonthlyCostSummary Calculate(IEnumerable<MonthlyCostDocument> documents)
    {
        var unique = documents.GroupBy(d => d.Id).Select(g => g.Last()).ToArray();
        bool Current(MonthlyCostDocument d) => d.Cost.Revision == d.Revision;
        bool IsCost(MonthlyCostDocument d) => Current(d) && d.Cost.IsCost;
        bool IsPrivate(MonthlyCostDocument d) => Current(d) && d.Cost.IsPrivate;
        var costs = unique.Where(IsCost).ToArray();
        var privateDocs = unique.Where(IsPrivate).ToArray();
        var keys = costs.Concat(privateDocs).Select(Fingerprint).Where(k => k.HasValue)
            .GroupBy(k => k!.Value).ToDictionary(g => g.Key, g => g.Count());
        decimal cents = 0m;
        int included = 0, omitted = 0;
        foreach (var d in costs)
        {
            var key = Fingerprint(d);
            if (d.Currency != "SEK" || d.Cost.Amount is not decimal value ||
                Math.Abs(value) > MaximumCents / 100m ||
                !Safe(value * 100m) || !Safe(cents + value * 100m) ||
                (key.HasValue && keys.GetValueOrDefault(key.Value) > 1))
            {
                omitted++;
                continue;
            }
            cents += value * 100m;
            included++;
        }
        int unclassified = unique.Count(d => !IsCost(d) && !IsPrivate(d) && !d.HasIncomeStatement &&
            d.AnalysisState is not ("manual_akarnet" or "income_review") && d.Status != "excluded");
        bool incomplete = omitted > 0 || unclassified > 0;
        decimal? total = included > 0 ? cents / 100m : privateDocs.Length > 0 && !incomplete ? 0m : null;
        return new(total, included, omitted, unclassified, incomplete);
    }
}
