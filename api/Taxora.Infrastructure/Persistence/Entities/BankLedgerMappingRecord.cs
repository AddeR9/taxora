namespace Taxora.Api.Data;

// Immutable first assignment. Reassignment needs a separate audited workflow.
public sealed class BankLedgerMappingRecord
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid BankAccountId { get; set; }
    public string LedgerAccount { get; set; } = "";
    public Guid AssignedBy { get; set; }
    public DateTimeOffset AssignedAt { get; set; }
}
