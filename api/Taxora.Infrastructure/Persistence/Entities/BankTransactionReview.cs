namespace Taxora.Api.Data;

// Append-only transaction decisions and preliminary manual costs; neither posts to the ledger.
public sealed class BankTransactionReview
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TransactionId { get; set; }
    public int Version { get; set; }
    public string Decision { get; set; } = "";
    public string? Category { get; set; }
    public decimal? BusinessAmount { get; set; }
    public Guid ReviewedByUserId { get; set; }
    public DateTimeOffset ReviewedAt { get; set; } = DateTimeOffset.UtcNow;
}
