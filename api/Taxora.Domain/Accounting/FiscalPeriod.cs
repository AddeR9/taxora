namespace Taxora.Domain.Accounting;

// Immutable monthly working-period snapshot. Locking is an internal workflow
// restriction, not a declaration that annual accounts or a VAT return are complete.
public sealed class FiscalPeriod
{
    public FiscalYear FiscalYear { get; }
    public Guid OrganizationId => FiscalYear.OrganizationId;
    public int Month { get; }
    public Guid Revision { get; }
    public DateOnly Start => new(FiscalYear.Year, Month, 1);
    public DateOnly End => new(FiscalYear.Year, Month, DateTime.DaysInMonth(FiscalYear.Year, Month));
    public Guid? LockedBy { get; }
    public DateTimeOffset? LockedAt { get; }
    public bool IsLocked => LockedAt.HasValue;

    internal FiscalPeriod(FiscalYear fiscalYear, int month, Guid revision)
        : this(fiscalYear, month, revision, null, null) { }

    private FiscalPeriod(FiscalYear fiscalYear, int month, Guid revision,
        Guid? lockedBy, DateTimeOffset? lockedAt)
    {
        ArgumentNullException.ThrowIfNull(fiscalYear);
        if (month is < 1 or > 12) throw new ArgumentOutOfRangeException(nameof(month));
        if (revision == Guid.Empty) throw new ArgumentException("Period revision is required.", nameof(revision));

        if (lockedBy.HasValue != lockedAt.HasValue || lockedBy == Guid.Empty || lockedAt == default(DateTimeOffset))
            throw new ArgumentException("Lock requires valid actor and timestamp.");
        FiscalYear = fiscalYear;
        Month = month;
        Revision = revision;
        LockedBy = lockedBy;
        LockedAt = lockedAt;
    }

    // Restore a historical period snapshot without changing its revision.
    public static FiscalPeriod Restore(FiscalYear fiscalYear, int month, Guid revision,
        Guid? lockedBy, DateTimeOffset? lockedAt) => new(fiscalYear, month, revision, lockedBy, lockedAt);

    public bool Contains(DateOnly date) => date >= Start && date <= End;

    // The application must authorize the actor, check readiness and atomically
    // replace the expected current revision. Old snapshots cannot enforce a lock.
    // Reopening, corrections and statutory close are deliberately not modeled here.
    public FiscalPeriod Lock(Guid expectedRevision, Guid newRevision, Guid actorId, DateTimeOffset lockedAt)
    {
        if (IsLocked) throw new InvalidOperationException("Period is already locked.");
        if (expectedRevision != Revision) throw new InvalidOperationException("Period revision is stale.");
        if (newRevision == Guid.Empty || newRevision == Revision)
            throw new ArgumentException("A new period revision is required.", nameof(newRevision));
        if (actorId == Guid.Empty) throw new ArgumentException("Lock actor is required.", nameof(actorId));
        if (lockedAt == default) throw new ArgumentOutOfRangeException(nameof(lockedAt));

        return new(FiscalYear, Month, newRevision, actorId, lockedAt);
    }
}
