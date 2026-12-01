using System.Text.Json;
using Taxora.Api.Data;

namespace Taxora.Api.Accounting;

// Preliminary taxonomy -> fixed BAS example mapping. Never approve or post automatically.
public sealed record PostingHint(string Category, string? ExpenseAccount, string? Evidence, string PaymentEvidence, string RuleVersion, string? DocumentKind, bool IsTestDocument, InvoiceLineAssessment? InvoiceLines = null, InvoiceAllocation? Allocation = null, LoanConfirmation? LoanConfirmation = null, LoanIdentity? LoanIdentity = null, LeaseConfirmation? LeaseConfirmation = null, InvoiceDateFacts? InvoiceDates = null);
public static class PostingSuggestion
{
    public static string? Build(DocumentReading reading)
    {
        var evidence = reading.ExpenseEvidence?.Trim();
        if (string.IsNullOrWhiteSpace(evidence) || evidence.Length > 180 || evidence.Any(char.IsControl)) evidence = null;
        var category = reading.ExpenseCategory ?? "unknown";
        var account = !reading.Ambiguous && evidence is not null && reading.Kind is ("receipt" or "invoice") ? ExpenseCategoryPolicy.SuggestedAccount(category) : null;
        var payment = reading.PaymentEvidence is ("card" or "cash" or "unpaid_invoice" or "bank_transfer")
            && !reading.Ambiguous ? reading.PaymentEvidence! : "unknown";
        var lines=InvoiceLineValidation.Assess(reading.InvoiceLines,reading.Gross);
        var lease=LeaseRules.IsLease(category,lines);
        if(lease) { account=null;category="vehicle_lease"; }
        var identity=!lease&&!reading.Ambiguous && !reading.IsTestDocument && reading.Kind=="invoice" && reading.Currency=="SEK"
            ? LoanRegistrationRules.Extract(reading.LoanIdentity,lines,reading.Gross) : null;
        var dates = DocumentDatePolicy.ExtractInvoiceDates(reading.Kind, reading.Ambiguous, reading.Date,
            reading.DueDate, reading.ServicePeriodStart, reading.ServicePeriodEnd);
        return JsonSerializer.Serialize(new PostingHint(account is null ? (category is "complex" or "vehicle_lease" ? category : "unknown") : category,
            account, evidence, payment, "bas-example-v2", reading.Kind is "receipt" or "invoice" ? reading.Kind : null, reading.IsTestDocument, lines, LoanIdentity:identity, InvoiceDates:dates), new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }
}
