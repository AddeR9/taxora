namespace Taxora.Api.Data;

// Imported evidence, not ledger postings. SEK only in the first adapter.
public sealed class BankImportAccount
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public string Label { get; set; } = "";
    public string NormalizedLabel { get; set; } = "";
    public string Kind { get; set; } = "";
    public string? BankIdentity { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class BankImportBatch
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AccountId { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public string Fingerprint { get; set; } = "";
    public string OriginalCsv { get; set; } = "";
    public byte[]? OriginalWorkbook { get; set; }
    public string? WorkbookFormat { get; set; }
    public int RowCount { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class BankImportTransaction
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid BatchId { get; set; }
    public int RowNumber { get; set; }
    public DateOnly BookingDate { get; set; }
    public string Description { get; set; } = "";
    public decimal Amount { get; set; }
}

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

public sealed class ManualExpenseDraft
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public DateOnly ExpenseDate { get; set; }
    public string Merchant { get; set; } = "";
    public decimal Amount { get; set; }
    public string Category { get; set; } = "";
    public string Payment { get; set; } = "";
    public Guid? DocumentId { get; set; }
    public string? Note { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

 // Historical reconciliation evidence. Released links are retained.
public sealed class BankDocumentLink
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TransactionId { get; set; }
    public Guid DocumentId { get; set; }
    public int ReviewVersion { get; set; }
    public Guid DocumentRevision { get; set; }
    public Guid ConfirmedByUserId { get; set; }
    public DateTimeOffset ConfirmedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? ReleasedByUserId { get; set; }
    public DateTimeOffset? ReleasedAt { get; set; }
}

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
