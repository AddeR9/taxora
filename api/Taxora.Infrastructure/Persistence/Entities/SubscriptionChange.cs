namespace Taxora.Api.Data;

// Append-only plan history helps audit future changes.
// A payment transition needs explicit customer consent and payment-provider integration.
public sealed class SubscriptionChange
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SubscriptionId { get; set; }
    public string? PreviousPlanCode { get; set; }
    public string NewPlanCode { get; set; } = "launch_free";
    public string Reason { get; set; } = "launch_grant";
    public Guid? ChangedByUserId { get; set; }
    public DateTimeOffset ChangedAt { get; set; } = DateTimeOffset.UtcNow;
}
