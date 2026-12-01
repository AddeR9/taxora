using System.Text.Json;
using Taxora.Api.Data;

namespace Taxora.Api.Accounting;

// Single adapter from persistence to the pure assessment policy.
internal static class DocumentAssessment
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    internal static PostingHint? ReadHint(AccountingDocument d) => ReadHint(d, out _);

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
    internal static string? SupplierIdentity(AccountingDocument d) =>
        MerchantIdentityPolicy.KnownIdentity(d.Supplier);

    internal static DocumentDateView DescribeDates(AccountingDocument d) =>
        DocumentDatePolicy.Describe(d.Kind, d.DocumentDate, d.Period, ReadHint(d)?.InvoiceDates);

    internal static DocumentAssessmentResult Evaluate(AccountingDocument d)
    {
        var h = ReadHint(d, out var invalid);
        DocumentHintFacts? facts = h is null ? null :
            new(h.Category, h.ExpenseAccount, h.DocumentKind, h.IsTestDocument, h.InvoiceLines, h.Allocation is not null);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Europe/Stockholm").DateTime);
        return DocumentAssessmentPolicy.Evaluate(new(d.Kind, d.Status, d.AnalysisState, d.PostingHintState,
            d.IncomeStatementJson is not null, d.PostingJson is not null, d.Period is not null,
            d.DocumentDate, d.Supplier, d.Currency, d.GrossAmount, d.VatAmount, facts, invalid), today);
    }
}
