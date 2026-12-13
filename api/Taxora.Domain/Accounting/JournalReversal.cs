namespace Taxora.Domain.Accounting;

// First correction slice: a full reversal of an original journal entry.
// This is not a new settlement or a negative payment. No new source allocation
// is created. A prepared reversal is not durable until atomically registered.
// Persistence must allocate a number from the shared journal sequence, enforce
// at most one reversal of the original, authorize and load the current period.
public sealed class JournalReversal
{
    public Guid Id { get; }
    public Guid OrganizationId { get; }
    public Guid OriginalEntryId { get; }
    public Guid OriginalFiscalYearId { get; }
    public long OriginalRegistrationNumber { get; }
    public Guid FiscalYearId { get; }
    public int FiscalYear { get; }
    public int Month { get; }
    public Guid PeriodRevision { get; }
    public long RegistrationNumber { get; }
    public DateOnly AccountingDate { get; }
    public string Reason { get; }
    public Guid RegisteredBy { get; }
    public DateTimeOffset RegisteredAt { get; }
    public IReadOnlyList<PostingLine> Lines { get; }
    public decimal TotalDebit { get; }
    public decimal TotalCredit { get; }

    private JournalReversal(Guid id, JournalEntry original, FiscalPeriod period,
        long registrationNumber, DateOnly accountingDate, string reason,
        Guid actorId, DateTimeOffset registeredAt)
    {
        Id = id;
        OrganizationId = original.OrganizationId;
        OriginalEntryId = original.Id;
        OriginalFiscalYearId = original.FiscalYearId;
        OriginalRegistrationNumber = original.RegistrationNumber;
        FiscalYearId = period.FiscalYear.Id;
        FiscalYear = period.FiscalYear.Year;
        Month = period.Month;
        PeriodRevision = period.Revision;
        RegistrationNumber = registrationNumber;
        AccountingDate = accountingDate;
        Reason = reason;
        RegisteredBy = actorId;
        RegisteredAt = registeredAt.ToUniversalTime();
        Lines = Array.AsReadOnly(original.Lines.Select(line => new PostingLine(
            line.Account, line.Side == PostingSide.Debit ? PostingSide.Credit : PostingSide.Debit,
            line.Amount)).ToArray());
        TotalDebit = Lines.Sum(line => line.Debit);
        TotalCredit = Lines.Sum(line => line.Credit);
    }

    // Same fiscal year only in this pilot. No implicit date or period selection.
    // Whether the explicit correction date is appropriate for statutory books
    // and VAT is a separate application policy; cross-year correction is deferred.
    public static JournalReversal PrepareRegistration(Guid id, JournalEntry original,
        FiscalPeriod currentPeriod, Guid expectedRevision, long registrationNumber,
        DateOnly accountingDate, string reason, Guid actorId, DateTimeOffset registeredAt)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(currentPeriod);
        if (id == Guid.Empty || id == original.Id || actorId == Guid.Empty)
            throw new ArgumentException("Distinct correction and actor identities are required.");
        if (registrationNumber <= original.RegistrationNumber)
            throw new ArgumentOutOfRangeException(nameof(registrationNumber));
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > 500 ||
            reason != reason.Trim() || reason.Any(char.IsControl))
            throw new ArgumentException("A valid correction reason is required.", nameof(reason));
        if (registeredAt == default || registeredAt < original.RegisteredAt)
            throw new ArgumentOutOfRangeException(nameof(registeredAt));
        if (currentPeriod.OrganizationId != original.OrganizationId ||
            currentPeriod.FiscalYear.Id != original.FiscalYearId ||
            currentPeriod.FiscalYear.Year != original.FiscalYear ||
            currentPeriod.Revision != expectedRevision || currentPeriod.IsLocked ||
            !currentPeriod.Contains(accountingDate) || accountingDate < original.AccountingDate)
            throw new InvalidOperationException("Correction requires an explicit admissible date in the same fiscal year.");

        return new(id, original, currentPeriod, registrationNumber, accountingDate, reason, actorId, registeredAt);
    }
}
