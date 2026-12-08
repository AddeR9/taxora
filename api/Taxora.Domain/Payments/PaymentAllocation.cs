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
        if (id == Guid.Empty || organizationId == Guid.Empty || paymentId == Guid.Empty ||
            documentId == Guid.Empty || documentRevision == Guid.Empty || confirmedBy == Guid.Empty)
            throw new ArgumentException("Allocation, source and confirmation identities are required.");
        ArgumentNullException.ThrowIfNull(amount);
        if (confirmedAt == default)
            throw new ArgumentOutOfRangeException(nameof(confirmedAt));
        if (releasedBy.HasValue != releasedAt.HasValue || releasedBy == Guid.Empty)
            throw new ArgumentException("Release requires both a valid actor and timestamp.");
        if (releasedAt.HasValue && releasedAt.Value < confirmedAt)
            throw new ArgumentOutOfRangeException(nameof(releasedAt));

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

    // Rehydrate previously confirmed evidence without performing a new confirmation.
    // The caller must establish provenance and authorization; this checks only
    // intrinsic invariants, not current revisions or aggregate settlement limits.
    public static PaymentAllocation Restore(Guid id, Guid organizationId, Guid paymentId,
        Guid documentId, Guid documentRevision, SekAmount amount, Guid confirmedBy,
        DateTimeOffset confirmedAt, Guid? releasedBy, DateTimeOffset? releasedAt) =>
        new(id, organizationId, paymentId, documentId, documentRevision, amount,
            confirmedBy, confirmedAt, releasedBy, releasedAt);

    public PaymentAllocation Release(Guid actorId, DateTimeOffset releasedAt)
    {
        if (!IsActive) throw new InvalidOperationException("Allocation has already been released.");
        if (actorId == Guid.Empty) throw new ArgumentException("Release actor is required.", nameof(actorId));
        if (releasedAt < ConfirmedAt) throw new ArgumentOutOfRangeException(nameof(releasedAt));
        return new(Id, OrganizationId, PaymentId, DocumentId, DocumentRevision, Amount,
            ConfirmedBy, ConfirmedAt, actorId, releasedAt);
    }
}
