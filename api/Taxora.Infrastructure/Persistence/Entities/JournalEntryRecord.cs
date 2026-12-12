namespace Taxora.Api.Data;

// Storage representation of the append-only journal; not a posting proposal.
public sealed class JournalEntryRecord
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid FiscalYearId { get; set; }
    public int FiscalYear { get; set; }
    public int Month { get; set; }
    public Guid PeriodRevision { get; set; }
    public long RegistrationNumber { get; set; }
    public Guid PostingId { get; set; }
    public Guid EventId { get; set; }
    public Guid DocumentId { get; set; }
    public Guid DocumentRevision { get; set; }
    public Guid PaymentId { get; set; }
    public Guid PaymentEvidenceId { get; set; }
    public Guid AllocationId { get; set; }
    public DateOnly AccountingDate { get; set; }
    public DateOnly EconomicDate { get; set; }
    public string Description { get; set; } = "";
    public string RuleVersion { get; set; } = "";
    public Guid ConfirmedBy { get; set; }
    public DateTimeOffset ConfirmedAt { get; set; }
    public Guid RegisteredBy { get; set; }
    public DateTimeOffset RegisteredAt { get; set; }
    public decimal TotalDebit { get; set; }
    public decimal TotalCredit { get; set; }
}
