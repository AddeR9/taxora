namespace Taxora.Api.Data;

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
