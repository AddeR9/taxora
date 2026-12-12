namespace Taxora.Application.Payments;

// Existing payments only. An explicit selection never creates a new payment.
public sealed record ManualBankPaymentCandidate(Guid DocumentId,Guid DocumentRevision,Guid PaymentId,
    string Supplier,DateOnly PaymentDate,decimal Amount);
