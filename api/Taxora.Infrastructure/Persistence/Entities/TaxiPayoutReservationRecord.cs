namespace Taxora.Api.Data;

// Immutable reservation facts with one audited release, before posting only.
public sealed class TaxiPayoutReservationRecord
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid IdentityId { get; set; }
    public Guid TransactionId { get; set; }
    public Guid MappingId { get; set; }
    public decimal Amount { get; set; }
    public DateOnly BookingDate { get; set; }
    public DateOnly Earliest { get; set; }
    public DateOnly Latest { get; set; }
    public string Reference { get; set; } = "";
    public Guid ReservedBy { get; set; }
    public DateTimeOffset ReservedAt { get; set; }
    public Guid? ReleasedBy { get; set; }
    public DateTimeOffset? ReleasedAt { get; set; }
}
