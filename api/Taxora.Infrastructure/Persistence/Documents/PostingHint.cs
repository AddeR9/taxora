namespace Taxora.Api.Accounting;

// Persisted proposal and confirmation metadata; not a ledger entry.
public sealed record PostingHint(string Category, string? ExpenseAccount, string? Evidence, string PaymentEvidence, string RuleVersion, string? DocumentKind, bool IsTestDocument, InvoiceLineAssessment? InvoiceLines = null, InvoiceAllocation? Allocation = null, LoanConfirmation? LoanConfirmation = null, LoanIdentity? LoanIdentity = null, LeaseConfirmation? LeaseConfirmation = null, InvoiceDateFacts? InvoiceDates = null);
