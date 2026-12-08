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

    private AccountingEvent(Guid id, Guid organizationId, Guid paymentId, Guid paymentEvidenceId,
        Guid allocationId, Guid documentId, Guid documentRevision, PaymentDirection direction,
        SekAmount amount, DateOnly occurredOn, Guid evidenceConfirmedBy, DateTimeOffset evidenceConfirmedAt)
    {
        if (id == Guid.Empty || organizationId == Guid.Empty || paymentId == Guid.Empty ||
            paymentEvidenceId == Guid.Empty || allocationId == Guid.Empty || documentId == Guid.Empty ||
            documentRevision == Guid.Empty || evidenceConfirmedBy == Guid.Empty)
            throw new ArgumentException("Event and source identities are required.");
        if (!Enum.IsDefined(direction)) throw new ArgumentOutOfRangeException(nameof(direction));
        ArgumentNullException.ThrowIfNull(amount);
        if (occurredOn == default) throw new ArgumentOutOfRangeException(nameof(occurredOn));
        if (evidenceConfirmedAt == default) throw new ArgumentOutOfRangeException(nameof(evidenceConfirmedAt));

        Id = id;
        OrganizationId = organizationId;
        PaymentId = paymentId;
        PaymentEvidenceId = paymentEvidenceId;
        AllocationId = allocationId;
        DocumentId = documentId;
        DocumentRevision = documentRevision;
        Direction = direction;
        Amount = amount;
        OccurredOn = occurredOn;
        EvidenceConfirmedBy = evidenceConfirmedBy;
        EvidenceConfirmedAt = evidenceConfirmedAt;
    }

    // Restore historical facts only. Does not verify current evidence, authorize
    // the reader or create a new recognized event.
    public static AccountingEvent Restore(Guid id, Guid organizationId, Guid paymentId,
        Guid paymentEvidenceId, Guid allocationId, Guid documentId, Guid documentRevision,
        PaymentDirection direction, SekAmount amount, DateOnly occurredOn,
        Guid evidenceConfirmedBy, DateTimeOffset evidenceConfirmedAt) =>
        new(id, organizationId, paymentId, paymentEvidenceId, allocationId, documentId,
            documentRevision, direction, amount, occurredOn, evidenceConfirmedBy, evidenceConfirmedAt);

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

        return new(id, payment.OrganizationId, payment.Id, payment.EvidenceId, allocation.Id,
            document.Id, document.Revision, payment.Direction, allocation.Amount, payment.PaymentDate,
            allocation.ConfirmedBy, allocation.ConfirmedAt);
    }
}
