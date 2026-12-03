namespace Taxora.Api.Data;

// Imported evidence, not ledger postings. SEK only in the first adapter.
public sealed class BankImportAccount
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public string Label { get; set; } = "";
    public string NormalizedLabel { get; set; } = "";
    public string Kind { get; set; } = "";
    public string? BankIdentity { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
