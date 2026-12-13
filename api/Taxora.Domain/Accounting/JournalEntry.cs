namespace Taxora.Domain.Accounting;

// Immutable journal entry for the initial single gross settlement scenario.
// A constructed entry is not yet a durable registration. The application/store
// must authorize, revalidate evidence/recognition, allocate the next number and
// insert atomically, with unique event and number constraints.
public sealed class JournalEntry
{
    public Guid Id { get; }
    public Guid OrganizationId { get; }
    public Guid FiscalYearId { get; }
    public int FiscalYear { get; }
    public int Month { get; }
    public Guid PeriodRevision { get; }
    public long RegistrationNumber { get; }
    public Guid PostingId { get; }
    public Guid EventId { get; }
    public Guid DocumentId { get; }
    public Guid DocumentRevision { get; }
    public Guid PaymentId { get; }
    public Guid PaymentEvidenceId { get; }
    public Guid AllocationId { get; }
    public DateOnly AccountingDate { get; }
    public DateOnly EconomicDate { get; }
    public string Description { get; }
    public string RuleVersion { get; }
    public Guid ConfirmedBy { get; }
    public DateTimeOffset ConfirmedAt { get; }
    public Guid RegisteredBy { get; }
    public DateTimeOffset RegisteredAt { get; }
    public IReadOnlyList<PostingLine> Lines { get; }
    public decimal TotalDebit { get; }
    public decimal TotalCredit { get; }

    private JournalEntry(Guid id, ConfirmedPosting confirmed, FiscalPeriod period,
        long registrationNumber, string description, Guid actorId, DateTimeOffset registeredAt)
    {
        var proposal = confirmed.Proposal;
        Id = id;
        OrganizationId = proposal.OrganizationId;
        FiscalYearId = period.FiscalYear.Id;
        FiscalYear = period.FiscalYear.Year;
        Month = period.Month;
        PeriodRevision = period.Revision;
        RegistrationNumber = registrationNumber;
        PostingId = proposal.Id;
        EventId = proposal.Event.Id;
        DocumentId = proposal.Event.DocumentId;
        DocumentRevision = proposal.Event.DocumentRevision;
        PaymentId = proposal.Event.PaymentId;
        PaymentEvidenceId = proposal.Event.PaymentEvidenceId;
        AllocationId = proposal.Event.AllocationId;
        AccountingDate = proposal.AccountingDate;
        EconomicDate = proposal.Event.OccurredOn;
        Description = description;
        RuleVersion = proposal.RuleVersion;
        ConfirmedBy = confirmed.ConfirmedBy;
        ConfirmedAt = confirmed.ConfirmedAt;
        RegisteredBy = actorId;
        RegisteredAt = registeredAt.ToUniversalTime();
        Lines = Array.AsReadOnly(proposal.Lines.ToArray());
        TotalDebit = proposal.TotalDebit;
        TotalCredit = proposal.TotalCredit;
    }

    // Only normal settlement proposals for now. Corrections, year-end and other
    // recognition scenarios must have explicit policies before ledger activation.
    public static JournalEntry PrepareRegistration(Guid id, ConfirmedPosting confirmed,
        FiscalPeriod currentPeriod, Guid expectedRevision, long registrationNumber,
        string description, Guid actorId, DateTimeOffset registeredAt)
    {
        ArgumentNullException.ThrowIfNull(confirmed);
        ArgumentNullException.ThrowIfNull(currentPeriod);
        if (id == Guid.Empty || actorId == Guid.Empty)
            throw new ArgumentException("Journal and actor identities are required.");
        if (registrationNumber <= 0)
            throw new ArgumentOutOfRangeException(nameof(registrationNumber));
        if (string.IsNullOrWhiteSpace(description) || description.Length > 500 ||
            description != description.Trim() || description.Any(char.IsControl))
            throw new ArgumentException("A valid entry description is required.", nameof(description));
        if (registeredAt == default || registeredAt < confirmed.ConfirmedAt)
            throw new ArgumentOutOfRangeException(nameof(registeredAt));
        var admission = PeriodPostingPolicy.Check(confirmed.Proposal, currentPeriod, expectedRevision);
        if (admission != PeriodPostingError.None)
            throw new InvalidOperationException($"Journal registration rejected: {admission}.");
        return new(id, confirmed, currentPeriod, registrationNumber, description, actorId, registeredAt);
    }
}
