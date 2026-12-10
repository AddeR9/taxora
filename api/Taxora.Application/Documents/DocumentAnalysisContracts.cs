using System.Text.Json.Serialization;

namespace Taxora.Api.Accounting;

public sealed record DocumentReading(
    [property: JsonPropertyName("kind")] string? Kind,
    [property: JsonPropertyName("date")] string? Date,
    [property: JsonPropertyName("supplier")] string? Supplier,
    [property: JsonPropertyName("currency")] string? Currency,
    [property: JsonPropertyName("gross")] decimal? Gross,
    [property: JsonPropertyName("vat")] decimal? Vat,
    [property: JsonPropertyName("ambiguous")] bool Ambiguous,
    [property: JsonPropertyName("expense_category")] string? ExpenseCategory,
    [property: JsonPropertyName("expense_evidence")] string? ExpenseEvidence,
    [property: JsonPropertyName("payment_evidence")] string? PaymentEvidence,
    [property: JsonPropertyName("is_test_document")] bool IsTestDocument = false,
    [property: JsonPropertyName("invoice_lines")] InvoiceLineReading[]? InvoiceLines = null,
    [property: JsonPropertyName("loan_identity")] LoanIdentityReading? LoanIdentity = null,
    [property: JsonPropertyName("due_date")] string? DueDate = null,
    [property: JsonPropertyName("service_period_start")] string? ServicePeriodStart = null,
    [property: JsonPropertyName("service_period_end")] string? ServicePeriodEnd = null,
    [property: JsonPropertyName("completed_payment_date")] string? CompletedPaymentDate = null,
    [property: JsonPropertyName("completed_payment_amount")] decimal? CompletedPaymentAmount = null,
    [property: JsonPropertyName("completed_payment_basis")] string? CompletedPaymentBasis = null);
public sealed record AnalysisResult(DocumentReading Reading, int? InputTokens, int? OutputTokens);

public interface IAccountingAnalyzer
{
    bool Enabled { get; }
    string Model { get; }
    Task<AnalysisResult> ReadAsync(byte[] bytes, string contentType, CancellationToken ct);
}
