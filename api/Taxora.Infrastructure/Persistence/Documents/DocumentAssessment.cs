using System.Text.Json;
using Taxora.Api.Data;

namespace Taxora.Api.Accounting;

// Single adapter from persistence to the pure assessment policy.
public static class DocumentAssessment
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static PostingHint? ReadHint(AccountingDocument d) => ReadHint(d, out _);

    private static PostingHint? ReadHint(AccountingDocument d, out bool invalid)
    {
        invalid = false;
        try
        {
            return d.PostingHintsJson is null ? null : JsonSerializer.Deserialize<PostingHint>(d.PostingHintsJson, JsonOptions);
        }
        catch (JsonException)
        {
            invalid = true;
            return null;
        }
    }

    // Public, curated proposal only. Never return an unknown raw name as a shared identity.
    public static string? SupplierIdentity(AccountingDocument d) =>
        MerchantIdentityPolicy.KnownIdentity(d.Supplier);

    // Internal suggestion only. Never creates a Payment or changes booking periods.
    public static DocumentPaymentProposal? ProposePayment(AccountingDocument d, DateOnly today)
    {
        if (d.Status != "needs_review" || d.AnalysisState != "sorted" || d.PostingHintState != "done" ||
            d.ExcludedAt != null || d.ReviewedAt != null || d.PostingJson != null || d.IncomeStatementJson != null ||
            d.Revision == Guid.Empty || OwnerCategoryOverride.Describe(d) is null)
            return null;
        var hint = ReadHint(d);
        if (hint is null || hint.IsTestDocument || hint.DocumentKind != d.Kind)
            return null;
        return DocumentPaymentProposalPolicy.Validate(hint.PaymentProposal, d.Kind, d.Currency,
            d.DocumentDate, d.GrossAmount, hint.PaymentEvidence, today);
    }

    public static DocumentDateView DescribeDates(AccountingDocument d) =>
        DocumentDatePolicy.Describe(d.Kind, d.DocumentDate, d.Period, ReadHint(d)?.InvoiceDates);

    public static DocumentAssessmentResult Evaluate(AccountingDocument d) =>
        DocumentAssessmentPolicy.Evaluate(Input(d), Today());

    public static DocumentAssessmentInput Input(AccountingDocument d)
    {
        var h = ReadHint(d, out var invalid);
        DocumentHintFacts? facts = h is null ? null :
            new(h.Category, h.ExpenseAccount, h.DocumentKind, h.IsTestDocument, h.InvoiceLines, h.Allocation is not null);
        return new(d.Kind, d.Status, d.AnalysisState, d.PostingHintState,
            d.IncomeStatementJson is not null, d.PostingJson is not null, d.Period is not null,
            d.DocumentDate, d.Supplier, d.Currency, d.GrossAmount, d.VatAmount, facts, invalid);
    }

    public static DateOnly Today() =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Europe/Stockholm").DateTime);
}
