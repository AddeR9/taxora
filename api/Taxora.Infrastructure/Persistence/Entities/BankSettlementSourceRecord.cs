namespace Taxora.Api.Data;

// Exact legacy reconciliation evidence used at explicit settlement registration.
public sealed class BankSettlementSourceRecord
{
    public Guid OrganizationId { get; set; }
    public Guid PaymentId { get; set; }
    public int Direction { get; set; }
    public Guid LinkId { get; set; }
    public Guid TransactionId { get; set; }
    public int ReviewVersion { get; set; }
}
