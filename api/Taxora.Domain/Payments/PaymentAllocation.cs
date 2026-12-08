namespace Taxora.Domain.Payments;

// Immutable evidence of an explicitly confirmed settlement allocation.
// Release creates a new historical state; the original confirmation is retained.
public sealed class PaymentAllocation
{
    public Guid Id { get; }
    public Guid OrganizationId { get; }
    public Guid PaymentId { get; }
    public Guid DocumentId { get; }
    public Guid DocumentRevision { get; }
    public SekAmount Amount { get; }
    public Guid ConfirmedBy { get; }
    public DateTimeOffset ConfirmedAt { get; }
    public Guid? ReleasedBy { get; }
    public DateTimeOffset? ReleasedAt { get; }
    public bool IsActive => ReleasedAt is null;

    internal PaymentAllocation(Guid id, Guid organizationId, Guid paymentId, Guid documentId,
        Guid documentRevision, SekAmount amount, Guid confirmedBy, DateTimeOffset confirmedAt,
        Guid? releasedBy = null, DateTimeOffset? releasedAt = null)
    {
        Id = id;
        OrganizationId = organizationId;
        PaymentId = paymentId;
        DocumentId = documentId;
        DocumentRevision = documentRevision;
        Amount = amount;
        ConfirmedBy = confirmedBy;
        ConfirmedAt = confirmedAt;
        ReleasedBy = releasedBy;
        ReleasedAt = releasedAt;
    }

    public PaymentAllocation Release(Guid actorId, DateTimeOffset releasedAt)
    {
        if (!IsActive) throw new InvalidOperationException("Allocation has already been released.");
        if (actorId == Guid.Empty) throw new ArgumentException("Release actor is required.", nameof(actorId));
        if (releasedAt < ConfirmedAt) throw new ArgumentOutOfRangeException(nameof(releasedAt));
        return new(Id, OrganizationId, PaymentId, DocumentId, DocumentRevision, Amount,
            ConfirmedBy, ConfirmedAt, actorId, releasedAt);
    }
}
