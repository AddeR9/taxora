namespace Taxora.Domain.Payments;

// Internal settlement status, not a document review or tax recognition status.
// No persisted enum or independent mutable status: derive from current evidence.
public enum PaymentStatus { Unknown, Unpaid, PartiallyPaid, Paid }
public enum PaymentStatusError { None, InvalidSnapshot, StaleDocumentRevision, InvalidUnpaidConfirmation, ConflictingEvidence }

// A current explicit assertion that nothing has been paid. Absence of bank matches,
// an invoice due date, and undoing a recorded payment are NOT unpaid evidence.
// Authorization and current source provenance must be established by the caller.
public sealed record UnpaidConfirmation(Guid OrganizationId, Guid DocumentId, Guid DocumentRevision,
    Guid ConfirmedBy, DateTimeOffset ConfirmedAt);

public sealed record PaymentStatusAssessment(PaymentStatus Status, decimal ConfirmedAmount,
    decimal UnallocatedAmount);

public sealed record PaymentStatusResult(PaymentStatusError Error, PaymentStatusAssessment? Assessment = null);

public static class PaymentStatusPolicy
{
    // Caller supplies the complete consistent allocation history for this document,
    // including released rows, from a tenant-scoped authoritative snapshot.
    // UnallocatedAmount is not proof of an outstanding debt.
    public static PaymentStatusResult Assess(SettlementDocument document,
        IReadOnlyCollection<PaymentAllocation> history, UnpaidConfirmation? unpaid = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(history);

        if (unpaid is not null &&
            (unpaid.OrganizationId != document.OrganizationId || unpaid.DocumentId != document.Id ||
             unpaid.DocumentRevision != document.Revision || unpaid.ConfirmedBy == Guid.Empty ||
             unpaid.ConfirmedAt == default))
            return new(PaymentStatusError.InvalidUnpaidConfirmation);

        var remaining = document.GrossAmount.Value;
        var seen = new HashSet<Guid>();
        var unpaidSuperseded = false;
        foreach (var allocation in history)
        {
            if (allocation is null || allocation.OrganizationId != document.OrganizationId ||
                allocation.DocumentId != document.Id || !seen.Add(allocation.Id))
                return new(PaymentStatusError.InvalidSnapshot);

            // An older assertion cannot become current again after undoing a payment.
            if (unpaid is not null && (allocation.ConfirmedAt >= unpaid.ConfirmedAt ||
                allocation.ReleasedAt is { } released && released >= unpaid.ConfirmedAt))
                unpaidSuperseded = true;

            if (!allocation.IsActive) continue;
            if (allocation.DocumentRevision != document.Revision)
                return new(PaymentStatusError.StaleDocumentRevision);
            if (allocation.Amount.Value > remaining)
                return new(PaymentStatusError.InvalidSnapshot);
            remaining -= allocation.Amount.Value;
        }

        var confirmed = document.GrossAmount.Value - remaining;
        if (unpaid is not null && !unpaidSuperseded && confirmed > 0m)
            return new(PaymentStatusError.ConflictingEvidence);

        var status = remaining == 0m ? PaymentStatus.Paid
            : confirmed > 0m ? PaymentStatus.PartiallyPaid
            : unpaid is not null && !unpaidSuperseded ? PaymentStatus.Unpaid
            : PaymentStatus.Unknown;
        return new(PaymentStatusError.None, new PaymentStatusAssessment(status, confirmed, remaining));
    }
}
