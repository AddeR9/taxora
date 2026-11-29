namespace Taxora.Api.Data;

// Confirmed vehicle identity; does not establish ownership, asset value or depreciation.
public sealed class BusinessVehicle
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public required string Registration { get; set; }
    public string? Model { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
