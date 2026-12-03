namespace Taxora.Api.Data;

public sealed class AgencyMember
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AgencyId { get; set; }
    public Guid UserId { get; set; }
    public string Role { get; set; } = "owner";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
