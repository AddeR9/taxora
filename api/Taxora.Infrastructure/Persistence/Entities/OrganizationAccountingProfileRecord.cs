namespace Taxora.Api.Data;

// Append-only owner-attested configuration, scoped by organization and year.
// No automatic migration of assumptions into existing customer profiles.
public sealed class OrganizationAccountingProfileRecord
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid FiscalYearId { get; set; }
    public int Version { get; set; }
    public int Method { get; set; }
    public int VatRegistration { get; set; }
    public int VatPeriod { get; set; }
    public Guid AttestedBy { get; set; }
    public DateTimeOffset AttestedAt { get; set; }
}
