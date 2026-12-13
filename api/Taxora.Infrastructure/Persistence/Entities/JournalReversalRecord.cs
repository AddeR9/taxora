namespace Taxora.Api.Data;

// Immutable through database guards; separate from source settlement proposals.
public sealed class JournalReversalRecord
{
    public Guid Id { get; set; }
    public bool ReplacementRequired { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid OriginalEntryId { get; set; }
    public Guid OriginalFiscalYearId { get; set; }
    public long OriginalRegistrationNumber { get; set; }
    public Guid FiscalYearId { get; set; }
    public int FiscalYear { get; set; }
    public int Month { get; set; }
    public Guid PeriodRevision { get; set; }
    public long RegistrationNumber { get; set; }
    public DateOnly AccountingDate { get; set; }
    public string Reason { get; set; } = "";
    public Guid RegisteredBy { get; set; }
    public DateTimeOffset RegisteredAt { get; set; }
    public decimal TotalDebit { get; set; }
    public decimal TotalCredit { get; set; }
}
