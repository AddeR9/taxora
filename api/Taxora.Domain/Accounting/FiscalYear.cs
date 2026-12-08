namespace Taxora.Domain.Accounting;

// Initial calendar-year scope. A fiscal year is not a document folder or a VAT return period.
// Non-calendar, shortened and extended financial years require a later explicit model.
public sealed class FiscalYear
{
    public Guid Id { get; }
    public Guid OrganizationId { get; }
    public int Year { get; }
    public DateOnly Start => new(Year, 1, 1);
    public DateOnly End => new(Year, 12, 31);

    public FiscalYear(Guid id, Guid organizationId, int year)
    {
        if (id == Guid.Empty || organizationId == Guid.Empty)
            throw new ArgumentException("Fiscal year and organization identities are required.");
        if (year is < 1 or > 9999) throw new ArgumentOutOfRangeException(nameof(year));
        Id = id;
        OrganizationId = organizationId;
        Year = year;
    }

    public bool Contains(DateOnly date) => date >= Start && date <= End;

    // One logical period per (fiscal year, month). The persistence boundary must
    // enforce uniqueness of fiscal years and periods and load current revisions.
    public FiscalPeriod OpenMonth(int month, Guid revision) => new(this, month, revision);
}
