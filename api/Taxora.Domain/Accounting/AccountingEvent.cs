using Taxora.Domain.Payments;

namespace Taxora.Domain.Accounting;

// Narrow initial event: a confirmed gross settlement of one document revision.
// Economic date is established by payment evidence, not by the posting period.
// Recognition, VAT, transfers, offsets and year-end events are separate policies.
public sealed class AccountingEvent
{
    public Guid Id { get; }
    public Guid OrganizationId { get; }
    public Guid PaymentId { get; }
    public Guid PaymentEvidenceId { get; }
    public Guid AllocationId { get; }
    public Guid DocumentId { get; }
    public Guid DocumentRevision { get; }
    public PaymentDirection Direction { get; }
    public SekAmount Amount { get; }
    public DateOnly OccurredOn { get; }
    public Guid EvidenceConfirmedBy { get; }
    public DateTimeOffset EvidenceConfirmedAt { get; }

    private AccountingEvent(Guid id, Payment payment, SettlementDocument document, PaymentAllocation allocation)
    {
        Id = id;
        OrganizationId = payment.OrganizationId;
        PaymentId = payment.Id;
        PaymentEvidenceId = payment.EvidenceId;
        AllocationId = allocation.Id;
        DocumentId = document.Id;
        DocumentRevision = document.Revision;
        Direction = payment.Direction;
        Amount = allocation.Amount;
        OccurredOn = payment.PaymentDate;
        EvidenceConfirmedBy = allocation.ConfirmedBy;
        EvidenceConfirmedAt = allocation.ConfirmedAt;
    }

    // The application must supply current, authorized evidence and enforce unique
    // recognition of the source allocation. This snapshot does not query persistence.
    public static AccountingEvent FromSettlement(Guid id, Payment payment,
        SettlementDocument document, PaymentAllocation allocation)
    {
        if (id == Guid.Empty) throw new ArgumentException("Event identity is required.", nameof(id));
        ArgumentNullException.ThrowIfNull(payment);
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(allocation);

        if (!allocation.IsActive ||
            payment.OrganizationId != document.OrganizationId ||
            allocation.OrganizationId != payment.OrganizationId ||
            allocation.PaymentId != payment.Id || allocation.DocumentId != document.Id ||
            allocation.DocumentRevision != document.Revision || payment.Direction != document.Direction ||
            allocation.Amount.Value > payment.Amount.Value || allocation.Amount.Value > document.GrossAmount.Value)
            throw new InvalidOperationException("Settlement evidence does not establish a current matching allocation.");

        return new(id, payment, document, allocation);
    }
}
