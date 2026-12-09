namespace Taxora.Api.Data;

// Storage representation only. Domain rules remain in Taxora.Domain.
public sealed class SettlementDocumentRecord
{
    public Guid OrganizationId { get; set; }
    public Guid DocumentId { get; set; }
    public Guid Revision { get; set; }
    public int Direction { get; set; }
    public decimal GrossAmount { get; set; }
}
