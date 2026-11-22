namespace Taxora.Api.Data;

// A verified transport/download record, not an audited accounting statement.
// Excel contents still require separate format and accounting validation.
public sealed class SourceDocument
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public Guid SyncRunId { get; set; }
    public Guid MonthlyReportId { get; set; }
    public string FileName { get; set; } = "";
    public string LocalStorageKey { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long ByteLength { get; set; }
    public string ValidationStatus { get; set; } = "pending_review";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
