using Taxora.Api.Accounting;

namespace Taxora.Application.Banking;

// Imported amounts are immutable facts. Reviews are append-only decisions, not postings.
public sealed record BankReviewInput(Guid TransactionId, int Version, string? Decision, string? Category, decimal? BusinessAmount);
public sealed record BankReviewFact(Guid TransactionId, decimal Amount, int Version);
public sealed record BankReviewDecision(Guid TransactionId, int Version, string Decision, string? Category, decimal? BusinessAmount);

public abstract record BankReviewScope
{
    private BankReviewScope() { }
    public sealed record Batch(Guid Id) : BankReviewScope;
    public sealed record Month(DateOnly Start) : BankReviewScope;
}

public enum BankReviewError { None, InvalidRequest, NotFound, ReviewChanged, InvalidReview }
public sealed record BankReviewResult(BankReviewError Error, int Count = 0);

public interface IBankReviewStore
{
    // Null means the batch or at least one requested transaction was not found in the authorized scope.
    Task<IReadOnlyList<BankReviewFact>?> ReadAsync(Guid organizationId, BankReviewScope scope,
        IReadOnlyList<Guid> transactionIds, CancellationToken ct);

    // All decisions must be appended atomically; false indicates a competing edit.
    Task<bool> AppendAsync(Guid userId, IReadOnlyList<BankReviewDecision> decisions, CancellationToken ct);
}

public sealed class SaveBankReviews(IBankReviewStore store)
{
    public async Task<BankReviewResult> ExecuteAsync(Guid organizationId, Guid userId,
        BankReviewScope scope, bool confirmed, IReadOnlyList<BankReviewInput>? rows, CancellationToken ct)
    {
        var limit = scope is BankReviewScope.Batch ? 500 : 5000;
        if (!confirmed || rows is null || rows.Count == 0 || rows.Count > limit ||
            rows.Any(row => row is null) || rows.Select(row => row.TransactionId).Distinct().Count() != rows.Count)
            return new(BankReviewError.InvalidRequest);

        var ids = rows.Select(row => row.TransactionId).ToArray();
        var facts = await store.ReadAsync(organizationId, scope, ids, ct);
        if (facts is null || facts.Count != ids.Length)
            return new(BankReviewError.NotFound);

        var byId = facts.ToDictionary(row => row.TransactionId);
        var decisions = new List<BankReviewDecision>(rows.Count);
        foreach (var row in rows)
        {
            if (!byId.TryGetValue(row.TransactionId, out var fact))
                return new(BankReviewError.NotFound);
            if (row.Version != fact.Version || row.Version == int.MaxValue)
                return new(BankReviewError.ReviewChanged);
            if (!BankReviewRules.Valid(fact.Amount, row.Decision, row.Category, row.BusinessAmount))
                return new(BankReviewError.InvalidReview);
            decisions.Add(new(row.TransactionId, row.Version + 1, row.Decision!, row.Category, row.BusinessAmount));
        }

        return await store.AppendAsync(userId, decisions, ct)
            ? new(BankReviewError.None, decisions.Count)
            : new(BankReviewError.ReviewChanged);
    }
}
