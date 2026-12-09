namespace Taxora.Api.Data;

// Storage representation only. Domain rules remain in Taxora.Domain.
public sealed class PaymentRecord
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid EvidenceId { get; set; }
    public int Direction { get; set; }
    public decimal Amount { get; set; }
    public DateOnly PaymentDate { get; set; }
}
