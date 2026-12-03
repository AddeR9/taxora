namespace Taxora.Api.Data;

public sealed class MonthlyReport
{
    public string? SalesPostingJson { get; set; }
    public string? SalesPostingHistoryJson { get; set; }
    public Guid? SalesPostingRevision { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public Guid? OrganizationId { get; set; }
    public DateOnly Period { get; set; }
    public string Source { get; set; } = "akarnet";
    public string Status { get; set; } = "pending_review";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
