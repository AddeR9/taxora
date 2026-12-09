namespace Taxora.Api.Data;

// Immutable snapshot through the registration use case, not a posted ledger entry.
public sealed class AccountingEventRecord
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid PaymentId { get; set; }
    public Guid PaymentEvidenceId { get; set; }
    public Guid AllocationId { get; set; }
    public Guid DocumentId { get; set; }
    public Guid DocumentRevision { get; set; }
    public int Direction { get; set; }
    public decimal Amount { get; set; }
    public DateOnly OccurredOn { get; set; }
    public Guid EvidenceConfirmedBy { get; set; }
    public DateTimeOffset EvidenceConfirmedAt { get; set; }
    public Guid RegisteredBy { get; set; }
    public DateTimeOffset RegisteredAt { get; set; }
}
