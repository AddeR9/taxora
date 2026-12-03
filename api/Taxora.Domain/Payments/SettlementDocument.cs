namespace Taxora.Domain.Payments;

// A particular verified revision of a payable/receivable document.
// Gross settlement is deliberately separate from business cost and deductible VAT.
public sealed class SettlementDocument
{
    public Guid Id { get; }
    public Guid OrganizationId { get; }
    public Guid Revision { get; }
    public PaymentDirection Direction { get; }
    public SekAmount GrossAmount { get; }

    public SettlementDocument(Guid id, Guid organizationId, Guid revision, PaymentDirection direction,
        SekAmount grossAmount)
    {
        if (id == Guid.Empty || organizationId == Guid.Empty || revision == Guid.Empty)
            throw new ArgumentException("Document, organization and revision identities are required.");
        if (!Enum.IsDefined(direction)) throw new ArgumentOutOfRangeException(nameof(direction));
        ArgumentNullException.ThrowIfNull(grossAmount);
        Id = id;
        OrganizationId = organizationId;
        Revision = revision;
        Direction = direction;
        GrossAmount = grossAmount;
    }
}
