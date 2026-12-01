using System.Globalization;

namespace Taxora.Api.Accounting;

// AI-extracted invoice dates are proposals, not payment or ledger evidence.
public sealed record InvoiceDateFacts(DateOnly SourceInvoiceDate, DateOnly? DueDate,
    DateOnly? ServicePeriodStart, DateOnly? ServicePeriodEnd);
public sealed record DocumentDateView(DateOnly? DocumentDate, string DocumentDateKind,
    DateOnly? DocumentMonth, DateOnly? DueDate, DateOnly? ServicePeriodStart,
    DateOnly? ServicePeriodEnd, string InvoiceDateFactsState);

public static class DocumentDatePolicy
{
    private static DateOnly? Parse(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var date) ? date : null;

    // Preserve the existing upload placement rule; a document month is not a
    // decision about the accounting method or the period of a journal entry.
    public static DateOnly? ResolveDocumentDate(string? kind, bool ambiguous, string? value, DateOnly today)
    {
        if (ambiguous || kind is not ("receipt" or "invoice" or "other") ||
            Parse(value) is not DateOnly date || date > today || date.Year < today.Year - 2)
            return null;
        return date;
    }

    public static DateOnly? DocumentMonth(DateOnly? date) =>
        date is DateOnly day ? new DateOnly(day.Year, day.Month, 1) : null;

    // Due dates and service dates may be in the future or precede the invoice.
    // Never use them as a fallback for the issue date; incomplete or reversed
    // service intervals stay unknown. No payment date is inferred from a PDF.
    public static InvoiceDateFacts? ExtractInvoiceDates(string? kind, bool ambiguous,
        string? invoiceDate, string? dueDate, string? serviceStart, string? serviceEnd)
    {
        if (kind != "invoice" || ambiguous || Parse(invoiceDate) is not DateOnly issued)
            return null;
        var due = Parse(dueDate);
        var start = Parse(serviceStart);
        var end = Parse(serviceEnd);
        if (start is null || end is null || start.Value > end.Value)
        {
            start = null;
            end = null;
        }
        return due is null && start is null ? null : new(issued, due, start, end);
    }

    // Only expose proposed invoice facts if their anchor agrees with the
    // currently stored document date. Manual month selection is independent.
    public static DocumentDateView Describe(string kind, DateOnly? documentDate,
        DateOnly? storedMonth, InvoiceDateFacts? facts)
    {
        var applicable = kind == "invoice" && documentDate.HasValue;
        var valid = applicable && facts is not null && facts.SourceInvoiceDate == documentDate;
        var intervalValid = valid && facts!.ServicePeriodStart is DateOnly start &&
            facts.ServicePeriodEnd is DateOnly end && start <= end;
        return new(documentDate, kind switch { "invoice" => "invoice_issue", "receipt" => "purchase", _ => "other" },
            storedMonth, valid ? facts!.DueDate : null,
            intervalValid ? facts!.ServicePeriodStart : null,
            intervalValid ? facts!.ServicePeriodEnd : null,
            !applicable ? "not_applicable" : facts is null ? "unknown" :
                valid ? "ai_proposed" : "date_conflict");
    }
}
