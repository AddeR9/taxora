namespace Taxora.Api.Data;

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
