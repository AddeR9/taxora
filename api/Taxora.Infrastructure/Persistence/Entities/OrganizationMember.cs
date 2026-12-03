namespace Taxora.Api.Data;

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
