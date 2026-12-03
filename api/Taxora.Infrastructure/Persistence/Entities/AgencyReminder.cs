namespace Taxora.Api.Data;

public sealed class AgencyReminder
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AgencyId { get; set; }
    public Guid CustomerUserId { get; set; }
    public Guid SenderUserId { get; set; }
    public Guid? OrganizationId { get; set; }
    public DateOnly? Period { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
