using System.Text.Json.Serialization;

namespace Taxora.Api.Accounting;

// Suggestions only. This service does not import, approve or post transactions.
public sealed record BankAiCandidate(Guid Id, string Description);
public sealed record BankAiReading(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("queue")] string Queue,
    [property: JsonPropertyName("category")] string? Category);

public interface IBankTransactionAnalyzer
{
    const int MaxBatchSize = 40;
    bool Enabled { get; }
    Task<IReadOnlyDictionary<Guid, BankMerchantSuggestion>> ClassifyAsync(
        IReadOnlyList<BankAiCandidate> candidates, CancellationToken ct);
}
