namespace Taxora.Api.Data;

// Storage representation. Domain validation remains in Taxora.Domain.
public sealed class PostingLineRecord
{
    public Guid OrganizationId { get; set; }
    public Guid PostingId { get; set; }
    public int LineNumber { get; set; }
    public string Account { get; set; } = "";
    public int Side { get; set; }
    public decimal Amount { get; set; }
}
