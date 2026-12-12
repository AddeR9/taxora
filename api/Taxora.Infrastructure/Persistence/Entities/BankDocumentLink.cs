namespace Taxora.Api.Data;

 // Historical reconciliation evidence. Released links are retained.
public sealed class BankDocumentLink
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TransactionId { get; set; }
    public Guid DocumentId { get; set; }
    // Supplemental bank evidence for an existing owner-attested payment, not a second payment.
    public Guid? SupplementalPaymentId { get; set; }
    public bool ExplicitSelection { get; set; }
    public int ReviewVersion { get; set; }
    public Guid DocumentRevision { get; set; }
    public Guid ConfirmedByUserId { get; set; }
    public DateTimeOffset ConfirmedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? ReleasedByUserId { get; set; }
    public DateTimeOffset? ReleasedAt { get; set; }
}
