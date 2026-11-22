namespace Taxora.Api.Data;

// V5 foundation: taxi operator (sole proprietor or AB), not driver/taximeter.
// An organisation is NOT legally verified merely because a Taxora user created it.
public sealed class Organization
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string DisplayName { get; set; } = "Åkeri – komplettera företagsuppgifter";
    // Selected UI source; changing it never revokes an existing provider session.
    public string? SelectedReportingCenterId { get; set; }
    // An organisation number may be a personal identifier for a sole trader.
    public string? OrganizationNumber { get; set; }
    public string? LegalForm { get; set; } // sole_proprietorship / limited_company / other
    public string ProfileStatus { get; set; } = "needs_details";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

// Users authenticate; organisations own accounting data.
// One user may eventually be a member of several taxi operators.
public sealed class OrganizationMember
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public Guid UserId { get; set; }
    public string Role { get; set; } = "owner"; // owner/admin/viewer, scoped per organisation
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

// This table is a future provider-neutral replacement for AkarnetConnections.
// Nothing writes to it until a trusted connector is wired to a tenant-aware API.
public sealed class ProviderConnection
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public string Provider { get; set; } = "akarnet";
    public string Status { get; set; } = "pending_auth";
    public string? IdentityType { get; set; }
    // Server-keyed HMAC fingerprint of authenticated external identity; never the raw email.
    // HMAC key MUST live outside the database. Uniqueness applies per provider.
    public string? ExternalIdentityFingerprint { get; set; }
    public string? SessionSecretReference { get; set; }
    public DateTimeOffset? LastAuthenticatedAt { get; set; }
    public DateTimeOffset? LastSyncedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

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
