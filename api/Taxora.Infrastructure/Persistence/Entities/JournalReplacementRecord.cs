namespace Taxora.Api.Data;

// Immutable reclassification. The linked reversal and original supply all
// other audit data and line amounts. SQL projects the deterministic lines.
public sealed class JournalReplacementRecord
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid FiscalYearId { get; set; }
    public Guid ReversalId { get; set; }
    public long RegistrationNumber { get; set; }
    public string ExpenseAccount { get; set; } = "";
}
