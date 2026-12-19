using System.Text.Json;
using Taxora.Api.Data;

namespace Taxora.Api.Accounting;

// Preliminary taxonomy -> fixed BAS example mapping. Never approve or post automatically.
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
        var paymentProposal = DocumentPaymentProposalPolicy.Extract(reading.Kind, reading.Ambiguous, reading.IsTestDocument,
            reading.Currency, reading.Date, reading.Gross, reading.PaymentEvidence, reading.CompletedPaymentDate,
            reading.CompletedPaymentAmount, reading.CompletedPaymentBasis);
        var displayCategory = account != null || category is "complex" or "vehicle_lease" ||
            (ExpenseCategoryPolicy.IsDisplayOnly(category) && !reading.Ambiguous && evidence != null && reading.Kind is ("receipt" or "invoice"))
            ? category : "unknown";
        return JsonSerializer.Serialize(new PostingHint(displayCategory,
            account, evidence, payment, "bas-example-v2", reading.Kind is "receipt" or "invoice" ? reading.Kind : null, reading.IsTestDocument, lines, LoanIdentity:identity, InvoiceDates:dates, PaymentProposal:paymentProposal), new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }
}
