namespace Taxora.Domain.Payments;

// Stable persisted values; never reorder or reuse them.
public enum PaymentDirection { Outgoing = 0, Incoming = 1 }

// Explicitly established payment evidence, not an AI proposal or a bank review.
// EvidenceId identifies the source evidence; deduplication belongs to the ingestion boundary.
public sealed class Payment
{
    public Guid Id { get; }
    public Guid OrganizationId { get; }
    public Guid EvidenceId { get; }
    public PaymentDirection Direction { get; }
    public SekAmount Amount { get; }
    // Established payment date, not the document date, due date or inferred ledger period.
    public DateOnly PaymentDate { get; }

    public Payment(Guid id, Guid organizationId, Guid evidenceId, PaymentDirection direction,
        SekAmount amount, DateOnly paymentDate)
    {
        if (id == Guid.Empty || organizationId == Guid.Empty || evidenceId == Guid.Empty)
            throw new ArgumentException("Payment, organization and evidence identities are required.");
        if (!Enum.IsDefined(direction)) throw new ArgumentOutOfRangeException(nameof(direction));
        if (paymentDate == default) throw new ArgumentOutOfRangeException(nameof(paymentDate));
        ArgumentNullException.ThrowIfNull(amount);

        Id = id;
        OrganizationId = organizationId;
        EvidenceId = evidenceId;
        Direction = direction;
        Amount = amount;
        PaymentDate = paymentDate;
    }
}
