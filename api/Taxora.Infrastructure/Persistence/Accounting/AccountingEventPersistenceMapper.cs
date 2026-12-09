using Taxora.Api.Data;
using Taxora.Domain.Accounting;
using Taxora.Domain.Payments;

namespace Taxora.Infrastructure.Persistence.Accounting;

public static class AccountingEventPersistenceMapper
{
    public static AccountingEventRecord ToRecord(AccountingEvent value, Guid registeredBy, DateTimeOffset registeredAt)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (registeredBy == Guid.Empty) throw new ArgumentException("Registration actor required.");
        if (registeredAt == default || registeredAt < value.EvidenceConfirmedAt)
            throw new ArgumentOutOfRangeException(nameof(registeredAt));
        return new AccountingEventRecord
        {
            Id = value.Id, OrganizationId = value.OrganizationId, PaymentId = value.PaymentId,
            PaymentEvidenceId = value.PaymentEvidenceId, AllocationId = value.AllocationId,
            DocumentId = value.DocumentId, DocumentRevision = value.DocumentRevision,
            Direction = (int)value.Direction, Amount = value.Amount.Value, OccurredOn = value.OccurredOn,
            EvidenceConfirmedBy = value.EvidenceConfirmedBy, EvidenceConfirmedAt = UtcMicroseconds(value.EvidenceConfirmedAt),
            RegisteredBy = registeredBy, RegisteredAt = UtcMicroseconds(registeredAt)
        };
    }

    public static AccountingEvent ToDomain(AccountingEventRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.RegisteredBy == Guid.Empty || row.RegisteredAt == default || row.RegisteredAt < row.EvidenceConfirmedAt)
            throw new InvalidOperationException("Invalid registration audit.");
        return AccountingEvent.Restore(row.Id, row.OrganizationId, row.PaymentId, row.PaymentEvidenceId,
            row.AllocationId, row.DocumentId, row.DocumentRevision, (PaymentDirection)row.Direction,
            new SekAmount(row.Amount), row.OccurredOn, row.EvidenceConfirmedBy, row.EvidenceConfirmedAt);
    }

    private static DateTimeOffset UtcMicroseconds(DateTimeOffset value) =>
        new(value.UtcDateTime.Ticks / 10 * 10, TimeSpan.Zero);
}
