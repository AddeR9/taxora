namespace Taxora.Api.Data;

// Imported evidence, not ledger postings. SEK only in the first adapter.
public sealed class BankImportAccount
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public string Label { get; set; } = "";
    public string NormalizedLabel { get; set; } = "";
    public string Kind { get; set; } = "";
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
