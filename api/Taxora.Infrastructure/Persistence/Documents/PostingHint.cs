namespace Taxora.Api.Accounting;

// Persisted proposal and confirmation metadata; not a ledger entry.
public sealed record PostingHint(string Category, string? ExpenseAccount, string? Evidence, string PaymentEvidence, string RuleVersion, string? DocumentKind, bool IsTestDocument, InvoiceLineAssessment? InvoiceLines = null, InvoiceAllocation? Allocation = null, LoanConfirmation? LoanConfirmation = null, LoanIdentity? LoanIdentity = null, LeaseConfirmation? LeaseConfirmation = null, InvoiceDateFacts? InvoiceDates = null, OwnerCategoryCorrection? OwnerCategoryCorrection = null, DocumentPaymentProposal? PaymentProposal = null);

public sealed record OwnerCategoryCorrection(string OriginalCategory, string? OriginalAccount, Guid ActorId, DateTimeOffset CorrectedAt);
