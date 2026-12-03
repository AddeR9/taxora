namespace Taxora.Api.Data;

// OAuth-style one-time authorization for a future private Åkarnet browser broker.
// This table NEVER stores passwords, cookies, or plaintext bearer grants.
public sealed class AkarnetLoginGrant
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public Guid UserId { get; set; }
    public required string TokenHash { get; set; }
    public string Status { get; set; } = "pending";
    public DateTimeOffset IssuedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }
}
