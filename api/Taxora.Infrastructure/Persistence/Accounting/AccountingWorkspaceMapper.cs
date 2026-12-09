using Taxora.Api.Data;
using Taxora.Domain.Accounting;
using Taxora.Domain.Payments;

namespace Taxora.Infrastructure.Persistence.Accounting;

public static class AccountingWorkspaceMapper
{
    public static FiscalYear ToDomain(FiscalYearRecord row) =>
        new(row.Id, row.OrganizationId, row.Year);

    public static FiscalPeriod ToDomain(FiscalPeriodRecord row, FiscalYear year)
    {
        if (row.OrganizationId != year.OrganizationId || row.FiscalYearId != year.Id ||
            row.OpenRevision == Guid.Empty ||
            (row.LockedAt is null ? row.Revision != row.OpenRevision : row.Revision == row.OpenRevision))
            throw new InvalidOperationException("Invalid period history.");
        return FiscalPeriod.Restore(year, row.Month, row.Revision, row.LockedBy, row.LockedAt);
    }

    public static (PostingRecord Header, PostingLineRecord[] Lines) ToRecords(
        ConfirmedPosting confirmed, FiscalPeriod period)
    {
        var proposal = confirmed.Proposal;
        if (PeriodPostingPolicy.Check(proposal, period, period.Revision) != PeriodPostingError.None ||
            proposal.Lines.Count > 1000)
            throw new InvalidOperationException("Proposal does not fit the open period.");
        return (new PostingRecord
        {
            Id = proposal.Id, OrganizationId = proposal.OrganizationId, EventId = proposal.Event.Id,
            FiscalYearId = period.FiscalYear.Id, Month = period.Month, PeriodRevision = period.Revision,
            AccountingDate = proposal.AccountingDate, RuleVersion = proposal.RuleVersion,
            ConfirmedBy = confirmed.ConfirmedBy, ConfirmedAt = UtcMicroseconds(confirmed.ConfirmedAt)
        }, proposal.Lines.Select((line, i) => new PostingLineRecord
        {
            OrganizationId = proposal.OrganizationId, PostingId = proposal.Id, LineNumber = i + 1,
            Account = line.Account, Side = (int)line.Side, Amount = line.Amount.Value
        }).ToArray());
    }

    // Historical read is allowed after locking. It checks the original open
    // revision, not the current locked revision, and never opens a new period.
    public static ConfirmedPosting ToDomain(PostingRecord row, IReadOnlyCollection<PostingLineRecord> lines,
        AccountingEvent evidence, FiscalPeriodRecord storedPeriod, FiscalYear year)
    {
        var current = ToDomain(storedPeriod, year);
        if (row.EventId != evidence.Id || row.OrganizationId != evidence.OrganizationId ||
            row.OrganizationId != current.OrganizationId || row.FiscalYearId != year.Id ||
            row.Month != current.Month || row.PeriodRevision != storedPeriod.OpenRevision ||
            !current.Contains(row.AccountingDate) || lines.Count is < 2 or > 1000)
            throw new InvalidOperationException("Invalid stored proposal scope.");
        var ordered = lines.OrderBy(l => l.LineNumber).ToArray();
        if (ordered.Where((l, i) => l.LineNumber != i + 1 ||
            l.OrganizationId != row.OrganizationId || l.PostingId != row.Id).Any())
            throw new InvalidOperationException("Invalid stored line identity or ordering.");
        var proposal = new Posting(row.Id, evidence, row.AccountingDate, row.RuleVersion,
            ordered.Select(l => new PostingLine(l.Account, (PostingSide)l.Side, new SekAmount(l.Amount))).ToArray());
        return proposal.Confirm(row.ConfirmedBy, row.ConfirmedAt);
    }

    internal static DateTimeOffset UtcMicroseconds(DateTimeOffset value) =>
        new(value.UtcDateTime.Ticks / 10 * 10, TimeSpan.Zero);
}
