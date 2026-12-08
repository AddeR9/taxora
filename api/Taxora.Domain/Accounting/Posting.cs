namespace Taxora.Domain.Accounting;

// Immutable proposed representation of a single gross settlement event.
// This is NOT a ledger entry. A future recognition policy must establish the
// accounting date, period, accounts, tax treatment and one-time recognition.
public sealed class Posting
{
    public Guid Id { get; }
    public AccountingEvent Event { get; }
    public Guid OrganizationId => Event.OrganizationId;
    public DateOnly AccountingDate { get; }
    public string RuleVersion { get; }
    public IReadOnlyList<PostingLine> Lines { get; }
    public decimal TotalDebit { get; }
    public decimal TotalCredit { get; }

    public Posting(Guid id, AccountingEvent accountingEvent, DateOnly accountingDate,
        string ruleVersion, IReadOnlyList<PostingLine> lines)
    {
        if (id == Guid.Empty) throw new ArgumentException("Posting identity is required.", nameof(id));
        ArgumentNullException.ThrowIfNull(accountingEvent);
        ArgumentNullException.ThrowIfNull(lines);
        if (accountingDate == default) throw new ArgumentOutOfRangeException(nameof(accountingDate));
        if (string.IsNullOrWhiteSpace(ruleVersion) || ruleVersion.Length > 100 ||
            ruleVersion != ruleVersion.Trim() || ruleVersion.Any(char.IsControl))
            throw new ArgumentException("A valid rule version is required.", nameof(ruleVersion));

        var snapshot = lines.ToArray();
        if (snapshot.Length < 2 || snapshot.Any(line => line is null))
            throw new ArgumentException("At least two valid posting lines are required.", nameof(lines));

        var debit = snapshot.Sum(line => line.Debit);
        var credit = snapshot.Sum(line => line.Credit);
        if (debit != credit)
            throw new InvalidOperationException("Posting must balance.");

        // This initial model represents one full allocated gross amount.
        // Compound/offset/adjustment events need their own recognition rules.
        if (debit != accountingEvent.Amount.Value)
            throw new InvalidOperationException("Posting must represent the allocated settlement amount.");

        Id = id;
        Event = accountingEvent;
        AccountingDate = accountingDate;
        RuleVersion = ruleVersion;
        Lines = Array.AsReadOnly(snapshot);
        TotalDebit = debit;
        TotalCredit = credit;
    }

    public ConfirmedPosting Confirm(Guid actorId, DateTimeOffset confirmedAt)
    {
        if (actorId == Guid.Empty) throw new ArgumentException("Confirmation actor is required.", nameof(actorId));
        if (confirmedAt == default || confirmedAt < Event.EvidenceConfirmedAt)
            throw new ArgumentOutOfRangeException(nameof(confirmedAt));
        return new(this, actorId, confirmedAt);
    }
}

// Confirmation is an immutable proposal snapshot, not posting to a ledger.
// Authorization, uniqueness and later correction/reversal belong to use cases
// and persistence. Confirming does not itself mutate the original proposal.
public sealed class ConfirmedPosting
{
    public Posting Proposal { get; }
    public Guid ConfirmedBy { get; }
    public DateTimeOffset ConfirmedAt { get; }

    internal ConfirmedPosting(Posting proposal, Guid confirmedBy, DateTimeOffset confirmedAt)
    {
        Proposal = proposal;
        ConfirmedBy = confirmedBy;
        ConfirmedAt = confirmedAt;
    }
}
