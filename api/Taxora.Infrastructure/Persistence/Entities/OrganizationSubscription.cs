namespace Taxora.Api.Data;

// Free launch plan is an active entitlement with NO payment method or invoices.
// This is a bookkeeping of desired plan state, NOT a payment implementation.
public sealed class OrganizationSubscription
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public string PlanCode { get; set; } = "launch_free";
    public string Status { get; set; } = "active";
    public string BillingInterval { get; set; } = "none"; // future: monthly/quarterly
    public string? BillingProvider { get; set; }
    public string? ProviderCustomerReference { get; set; }
    public string? ProviderSubscriptionReference { get; set; }
    public DateTimeOffset? CurrentPeriodEnd { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
