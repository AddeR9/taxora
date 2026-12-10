using System.Globalization;
using Taxora.Domain.Payments;

namespace Taxora.Api.Accounting;

// AI-extracted facts are proposals, not established settlement evidence.
// Anchors prevent reuse after the document's basic facts change.
public sealed record DocumentPaymentProposal(string SourceKind, DateOnly SourceDocumentDate,
    decimal SourceGross, DateOnly ProposedPaymentDate, decimal ProposedAmount, string Basis);

public static class DocumentPaymentProposalPolicy
{
    private static DateOnly? Parse(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var date) && date != default ? date : null;

    private static bool ValidAmount(decimal? amount) =>
        amount is decimal a && a > 0m && a <= SekAmount.Maximum && decimal.Round(a, 2) == a;

    private static bool ValidBasis(string? kind, string? method, string? basis) =>
        kind switch
        {
            "receipt" => basis == "receipt_completed_payment" && method is ("card" or "cash" or "bank_transfer"),
            "invoice" => basis == "invoice_paid_confirmation" && method is ("card" or "cash" or "bank_transfer" or "unknown"),
            _ => false
        };

    public static DocumentPaymentProposal? Extract(string? kind, bool ambiguous, bool testDocument,
        string? currency, string? documentDate, decimal? gross, string? method,
        string? paymentDate, decimal? paidAmount, string? basis)
    {
        if (ambiguous || testDocument || currency != "SEK" || !ValidBasis(kind, method, basis) ||
            !ValidAmount(gross) || !ValidAmount(paidAmount) || gross != paidAmount ||
            Parse(documentDate) is not DateOnly sourceDate || Parse(paymentDate) is not DateOnly paidDate ||
            paidDate < sourceDate || (kind == "receipt" && paidDate != sourceDate))
            return null;
        return new(kind!, sourceDate, gross!.Value, paidDate, paidAmount!.Value, basis!);
    }

    // Revalidate stored proposals against the current document and current date.
    // Unknown or inconsistent data means no suggestion, not an unpaid status.
    public static DocumentPaymentProposal? Validate(DocumentPaymentProposal? proposal, string? kind,
        string? currency, DateOnly? documentDate, decimal? gross, string? method, DateOnly today)
    {
        if (proposal is null || today == default || currency != "SEK" ||
            proposal.SourceKind != kind || proposal.SourceDocumentDate != documentDate ||
            proposal.SourceDocumentDate == default || proposal.ProposedPaymentDate == default ||
            proposal.SourceGross != gross || !ValidAmount(gross) ||
            proposal.ProposedAmount != gross || !ValidBasis(kind, method, proposal.Basis) ||
            proposal.ProposedPaymentDate < proposal.SourceDocumentDate || proposal.ProposedPaymentDate > today ||
            (kind == "receipt" && proposal.ProposedPaymentDate != proposal.SourceDocumentDate))
            return null;
        return proposal;
    }
}
