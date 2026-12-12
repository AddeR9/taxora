namespace Taxora.Api.Data;

// Storage representation of the append-only journal; not a posting proposal.
public sealed class JournalEntryLineRecord
{
    public Guid OrganizationId { get; set; }
    public Guid JournalEntryId { get; set; }
    public int LineNumber { get; set; }
    public string Account { get; set; } = "";
    public int Side { get; set; }
    public decimal Amount { get; set; }
}
