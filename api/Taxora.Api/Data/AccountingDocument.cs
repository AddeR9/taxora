namespace Taxora.Api.Data;

// Customer-uploaded original, independent of the Åkarnet SyncRun/SourceDocument lifecycle.
public sealed class AccountingDocument
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public Guid UploadedByUserId { get; set; }
    public required string FileName { get; set; }
    public required string ContentType { get; set; }
    public required string ObjectKey { get; set; }
    public required string Sha256 { get; set; }
    public long ByteLength { get; set; }
    public string Kind { get; set; } = "other";
    public DateOnly? Period { get; set; }
    public string Status { get; set; } = "needs_review";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ExcludedAt { get; set; }
    public Guid? ExcludedByUserId { get; set; }
}
