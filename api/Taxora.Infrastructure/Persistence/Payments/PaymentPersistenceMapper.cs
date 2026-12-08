using Taxora.Api.Data;
using Taxora.Domain.Payments;

namespace Taxora.Infrastructure.Persistence.Payments;

// Pure mapping only. No database access, authorization or new confirmation.
// An allocation must be mapped with its exact historical document revision.
public static class PaymentPersistenceMapper
{
    public static PaymentRecord ToRecord(Payment payment)
    {
        ArgumentNullException.ThrowIfNull(payment);
        return new PaymentRecord
        {
            Id = payment.Id, OrganizationId = payment.OrganizationId,
            EvidenceId = payment.EvidenceId, Direction = (int)payment.Direction,
            Amount = payment.Amount.Value, PaymentDate = payment.PaymentDate
        };
    }

    public static Payment ToDomain(PaymentRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new Payment(row.Id, row.OrganizationId, row.EvidenceId,
            ReadDirection(row.Direction), new SekAmount(row.Amount), row.PaymentDate);
    }

    public static SettlementDocumentRecord ToRecord(SettlementDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return new SettlementDocumentRecord
        {
            OrganizationId = document.OrganizationId, DocumentId = document.Id,
            Revision = document.Revision, Direction = (int)document.Direction,
            GrossAmount = document.GrossAmount.Value
        };
    }

    public static SettlementDocument ToDomain(SettlementDocumentRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new SettlementDocument(row.DocumentId, row.OrganizationId, row.Revision,
            ReadDirection(row.Direction), new SekAmount(row.GrossAmount));
    }

    public static PaymentAllocationRecord ToRecord(PaymentAllocation allocation,
        Payment payment, SettlementDocument document)
    {
        ArgumentNullException.ThrowIfNull(allocation);
        ArgumentNullException.ThrowIfNull(payment);
        ArgumentNullException.ThrowIfNull(document);
        ValidateReferences(allocation, payment, document, payment.Direction);
        var confirmedAt = StorageTimestamp(allocation.ConfirmedAt);
        var releasedAt = allocation.ReleasedAt is { } time
            ? StorageTimestamp(time) : (DateTimeOffset?)null;
        if (confirmedAt == default)
            throw new InvalidOperationException("Confirmation timestamp is outside storage precision.");
        return new PaymentAllocationRecord
        {
            Id = allocation.Id, OrganizationId = allocation.OrganizationId,
            PaymentId = allocation.PaymentId, DocumentId = allocation.DocumentId,
            DocumentRevision = allocation.DocumentRevision, Direction = (int)payment.Direction,
            Amount = allocation.Amount.Value, ConfirmedBy = allocation.ConfirmedBy,
            ConfirmedAt = confirmedAt, ReleasedBy = allocation.ReleasedBy, ReleasedAt = releasedAt
        };
    }

    public static PaymentAllocation ToDomain(PaymentAllocationRecord row,
        Payment payment, SettlementDocument document)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(payment);
        ArgumentNullException.ThrowIfNull(document);
        var direction = ReadDirection(row.Direction);
        var allocation = PaymentAllocation.Restore(row.Id, row.OrganizationId, row.PaymentId,
            row.DocumentId, row.DocumentRevision, new SekAmount(row.Amount), row.ConfirmedBy,
            row.ConfirmedAt, row.ReleasedBy, row.ReleasedAt);
        ValidateReferences(allocation, payment, document, direction);
        return allocation;
    }

    private static PaymentDirection ReadDirection(int value) => value switch
    {
        0 => PaymentDirection.Outgoing,
        1 => PaymentDirection.Incoming,
        _ => throw new ArgumentOutOfRangeException(nameof(value), "Unknown persisted payment direction.")
    };

    private static void ValidateReferences(PaymentAllocation allocation, Payment payment,
        SettlementDocument document, PaymentDirection direction)
    {
        if (allocation.OrganizationId != payment.OrganizationId ||
            allocation.OrganizationId != document.OrganizationId ||
            allocation.PaymentId != payment.Id || allocation.DocumentId != document.Id ||
            allocation.DocumentRevision != document.Revision ||
            direction != payment.Direction || direction != document.Direction ||
            allocation.Amount.Value > payment.Amount.Value ||
            allocation.Amount.Value > document.GrossAmount.Value)
            throw new InvalidOperationException("Allocation does not match its stored payment and document revision.");
    }

    // PostgreSQL timestamptz uses UTC and microsecond precision, not .NET's 100 ns
    // ticks. Canonicalize explicitly; payment dates and monetary amounts are unchanged.
    private static DateTimeOffset StorageTimestamp(DateTimeOffset value)
    {
        var ticks = value.UtcDateTime.Ticks;
        return new DateTimeOffset(ticks - ticks % 10, TimeSpan.Zero);
    }
}
