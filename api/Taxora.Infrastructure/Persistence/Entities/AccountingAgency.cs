namespace Taxora.Api.Data;

// An accounting agency is not publicly discoverable until explicitly approved.
public sealed class AccountingAgency
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Name { get; set; }
    public required string OrganizationNumber { get; set; }
    public string DirectoryStatus { get; set; } = "pending_review";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
