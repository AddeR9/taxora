namespace Taxora.Api.Data;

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
