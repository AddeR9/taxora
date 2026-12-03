namespace Taxora.Domain.Accounting;

public enum PeriodPostingError
{
    None, OrganizationMismatch, DateOutsidePeriod, StalePeriodRevision, PeriodLocked
}

// Admission check for a proposed posting against an explicitly supplied working
// period. Does not determine the correct accounting date, authorize the caller,
// recognize a source or write a ledger entry.
public static class PeriodPostingPolicy
{
    public static PeriodPostingError Check(Posting posting, FiscalPeriod period, Guid expectedRevision)
    {
        ArgumentNullException.ThrowIfNull(posting);
        ArgumentNullException.ThrowIfNull(period);

        if (posting.OrganizationId != period.OrganizationId)
            return PeriodPostingError.OrganizationMismatch;
        if (!period.Contains(posting.AccountingDate))
            return PeriodPostingError.DateOutsidePeriod;
        if (expectedRevision != period.Revision)
            return PeriodPostingError.StalePeriodRevision;
        if (period.IsLocked)
            return PeriodPostingError.PeriodLocked;

        return PeriodPostingError.None;
    }
}
