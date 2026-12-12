namespace Taxora.Api.Data;

// Storage representation. Domain validation remains in Taxora.Domain.
public sealed class PostingRecord
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid EventId { get; set; }
    public Guid FiscalYearId { get; set; }
    public int Month { get; set; }
    public Guid PeriodRevision { get; set; }
    public DateOnly AccountingDate { get; set; }
    public string RuleVersion { get; set; } = "";
    public Guid ConfirmedBy { get; set; }
    public DateTimeOffset ConfirmedAt { get; set; }
    public Guid? CancelledBy { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
}
