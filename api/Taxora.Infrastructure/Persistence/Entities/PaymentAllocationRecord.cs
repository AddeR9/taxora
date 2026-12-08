namespace Taxora.Api.Data;

// Storage representation only. Domain rules remain in Taxora.Domain.
public sealed class PaymentAllocationRecord
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid PaymentId { get; set; }
    public Guid DocumentId { get; set; }
    public Guid DocumentRevision { get; set; }
    public int Direction { get; set; }
    public decimal Amount { get; set; }
    public Guid ConfirmedBy { get; set; }
    public DateTimeOffset ConfirmedAt { get; set; }
    public Guid? ReleasedBy { get; set; }
    public DateTimeOffset? ReleasedAt { get; set; }
}
