namespace Taxora.Api.Data;

public sealed class AgencyClientLink
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? CustomerUserId { get; set; }
    public Guid? OrganizationId { get; set; }
    public Guid? AgencyId { get; set; }
    public string? InvitedEmailNormalized { get; set; }
    // Email requested by the accounting firm. This does not grant document access.
    public string? InvitedCustomerEmailNormalized { get; set; }
    public string Status { get; set; } = "pending_agency";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ActivatedAt { get; set; }
}
