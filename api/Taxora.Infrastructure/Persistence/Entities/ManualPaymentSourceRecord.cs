namespace Taxora.Api.Data;

// Explicit owner-attested source. Confirmation actor and time are retained on the allocation.
public sealed class ManualPaymentSourceRecord
{
    public Guid OrganizationId { get; set; }
    public Guid PaymentId { get; set; }
    public int Direction { get; set; }
    public Guid DocumentId { get; set; }
    public Guid DocumentRevision { get; set; }
}
