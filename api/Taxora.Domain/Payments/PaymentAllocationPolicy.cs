namespace Taxora.Domain.Payments;

public enum PaymentAllocationError
{
    None, InvalidConfirmation, OrganizationMismatch, DirectionMismatch, DuplicateAllocation,
    StaleDocumentRevision, InvalidSnapshot, PaymentAmountExceeded, DocumentAmountExceeded
}

public sealed record PaymentAllocationResult(PaymentAllocationError Error, PaymentAllocation? Allocation = null);

// Pure settlement rules. The caller must provide a complete, consistent snapshot of
// allocations touching either identity, including released history. Future persistence
// must recheck this snapshot and append atomically; this policy alone is not a concurrency guard.
public static class PaymentAllocationPolicy
{
    public static PaymentAllocationResult Confirm(Payment payment, SettlementDocument document,
        Guid expectedDocumentRevision, SekAmount amount, Guid allocationId, Guid confirmedBy,
        DateTimeOffset confirmedAt, IReadOnlyCollection<PaymentAllocation> existing)
    {
        ArgumentNullException.ThrowIfNull(payment);
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(amount);
        ArgumentNullException.ThrowIfNull(existing);

        if (allocationId == Guid.Empty || confirmedBy == Guid.Empty || confirmedAt == default)
            return new(PaymentAllocationError.InvalidConfirmation);
        if (payment.OrganizationId != document.OrganizationId)
            return new(PaymentAllocationError.OrganizationMismatch);
        if (payment.Direction != document.Direction)
            return new(PaymentAllocationError.DirectionMismatch);
        if (expectedDocumentRevision != document.Revision)
            return new(PaymentAllocationError.StaleDocumentRevision);

        var paymentRemaining = payment.Amount.Value;
        var documentRemaining = document.GrossAmount.Value;
        var seen = new HashSet<Guid>();

        foreach (var allocation in existing)
        {
            if (allocation is null || allocation.OrganizationId != payment.OrganizationId ||
                (allocation.PaymentId != payment.Id && allocation.DocumentId != document.Id) ||
                !seen.Add(allocation.Id))
                return new(PaymentAllocationError.InvalidSnapshot);
            if (allocation.Id == allocationId)
                return new(PaymentAllocationError.DuplicateAllocation);
            if (!allocation.IsActive) continue;

            if (allocation.DocumentId == document.Id)
            {
                if (allocation.DocumentRevision != document.Revision)
                    return new(PaymentAllocationError.StaleDocumentRevision);
                if (allocation.Amount.Value > documentRemaining)
                    return new(PaymentAllocationError.InvalidSnapshot);
                documentRemaining -= allocation.Amount.Value;
            }

            if (allocation.PaymentId == payment.Id)
            {
                if (allocation.Amount.Value > paymentRemaining)
                    return new(PaymentAllocationError.InvalidSnapshot);
                paymentRemaining -= allocation.Amount.Value;
            }
        }

        if (amount.Value > paymentRemaining) return new(PaymentAllocationError.PaymentAmountExceeded);
        if (amount.Value > documentRemaining) return new(PaymentAllocationError.DocumentAmountExceeded);

        return new(PaymentAllocationError.None, new PaymentAllocation(allocationId, payment.OrganizationId,
            payment.Id, document.Id, document.Revision, amount, confirmedBy, confirmedAt));
    }
}
