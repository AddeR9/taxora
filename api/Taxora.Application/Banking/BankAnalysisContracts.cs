namespace Taxora.Api.Accounting;

public sealed record BankAiCandidate(Guid Id, string Description);

public interface IBankTransactionAnalyzer
{
    const int MaxBatchSize = 40;
    bool Enabled { get; }
    Task<IReadOnlyDictionary<Guid, BankMerchantSuggestion>> ClassifyAsync(
        IReadOnlyList<BankAiCandidate> candidates, CancellationToken ct);
}
