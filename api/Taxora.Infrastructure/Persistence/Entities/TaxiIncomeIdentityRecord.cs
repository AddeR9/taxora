namespace Taxora.Api.Data;

// First provenance for a stable provider event identity, not a journal row.
public sealed class TaxiIncomeIdentityRecord
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public int Provider { get; set; }
    public string ProviderAccountKey { get; set; } = "";
    public int Kind { get; set; }
    public string ExternalEventKey { get; set; } = "";
    public Guid ReportId { get; set; }
    public Guid SourceRevision { get; set; }
    public Guid EvidenceId { get; set; }
    public Guid ReservedBy { get; set; }
    public DateTimeOffset ReservedAt { get; set; }
}
