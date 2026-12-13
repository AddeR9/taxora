namespace Taxora.Api.Data;

// Immutable through database guards; separate from source settlement proposals.
public sealed class JournalReversalLineRecord
{
    public Guid OrganizationId { get; set; }
    public Guid JournalReversalId { get; set; }
    public int LineNumber { get; set; }
    public string Account { get; set; } = "";
    public int Side { get; set; }
    public decimal Amount { get; set; }
}
