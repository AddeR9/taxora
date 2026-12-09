namespace Taxora.Api.Data;

// Storage representation. Domain validation remains in Taxora.Domain.
public sealed class FiscalYearRecord
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public int Year { get; set; }
}
