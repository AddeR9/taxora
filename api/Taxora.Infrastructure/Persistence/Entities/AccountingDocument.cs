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
    public string AnalysisState { get; set; } = "manual";
    public DateTimeOffset? AnalysisStartedAt { get; set; }
    public Guid? AnalysisClaim { get; set; }
    public DateOnly? DocumentDate { get; set; }
    public string? Supplier { get; set; }
    public string? Currency { get; set; }
    public decimal? GrossAmount { get; set; }
    public decimal? VatAmount { get; set; }
    public string? AnalysisModel { get; set; }
    public Guid Revision { get; set; }
    public string? IncomeStatementJson { get; set; }
    public string? PostingHintsJson { get; set; }
    public string? PostingHintState { get; set; }
    public DateTimeOffset? PostingHintStartedAt { get; set; }
    public int? AIInputTokens { get; set; }
    public int? AIOutputTokens { get; set; }
    public int? HintInputTokens { get; set; }
    public int? HintOutputTokens { get; set; }
    public string? PostingJson { get; set; }
    public string? ReviewHistoryJson { get; set; }
    public string? ReviewBeforeJson { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public Guid? ReviewedByUserId { get; set; }
    public Guid? ReviewedByAgencyId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ExcludedAt { get; set; }
    public Guid? ExcludedByUserId { get; set; }
}
