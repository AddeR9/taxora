namespace Taxora.Api.Data;

// Cached suggestions, independent of confirmed reviews.
public sealed class BankAiSuggestion
{
    public Guid TransactionId { get; set; }
    public string Queue { get; set; } = "";
    public string? Category { get; set; }
    public string Model { get; set; } = "";
    public int StrategyVersion { get; set; }
    public DateTimeOffset AnalyzedAt { get; set; }
}
