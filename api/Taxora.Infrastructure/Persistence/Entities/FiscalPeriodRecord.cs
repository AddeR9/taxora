namespace Taxora.Api.Data;

// Storage representation. Domain validation remains in Taxora.Domain.
public sealed class FiscalPeriodRecord
{
    public Guid OrganizationId { get; set; }
    public Guid FiscalYearId { get; set; }
    public int Month { get; set; }
    public Guid OpenRevision { get; set; }
    public Guid Revision { get; set; }
    public Guid? LockedBy { get; set; }
    public DateTimeOffset? LockedAt { get; set; }
}
