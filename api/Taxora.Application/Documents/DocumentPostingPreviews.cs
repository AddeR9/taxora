using Taxora.Api.Accounting;

namespace Taxora.Application.Documents;

public sealed record ExpensePreviewCommand(string? ExpenseAccount, string? PaymentAccount,
    decimal? DeductibleVat, bool PaymentConfirmed, bool VatConfirmed);
public sealed record LoanPreviewCommand(Guid Revision, string? LoanAccount, string? PaymentAccount,
    bool LoanConfirmed, bool PaymentConfirmed, bool NoVatConfirmed, bool FeeTreatmentConfirmed);

public enum DocumentPreviewError { None, NotFound, SpecialReviewRequired, ExpenseValidationUnavailable,
    StaleRevision, LoanValidationUnavailable }
public sealed record DocumentPostingPreview(Guid Revision, string RuleVersion, ExpenseDraftResult Preview);
public sealed record DocumentPreviewResult(DocumentPreviewError Error, DocumentPostingPreview? Value = null);

public sealed record ExpensePreviewFacts(Guid Revision, bool SpecialReviewRequired,
    ExpenseValidationResult? Validation, decimal? Gross, decimal? Vat);
public sealed record LoanPreviewFacts(Guid Revision, string Kind, string AnalysisState, bool HasIncomeStatement,
    DateOnly? DocumentDate, string? Supplier, string? Currency, decimal? Gross, decimal? Vat,
    string? HintKind, bool IsTestDocument, InvoiceLineAssessment? InvoiceLines);

public interface IDocumentPostingPreviewSource
{
    Task<ExpensePreviewFacts?> ReadExpenseAsync(Guid organizationId, Guid documentId, CancellationToken ct);
    Task<LoanPreviewFacts?> ReadLoanAsync(Guid organizationId, Guid documentId, CancellationToken ct);
}

public sealed class PreviewExpensePosting(IDocumentPostingPreviewSource source)
{
    public async Task<DocumentPreviewResult> ExecuteAsync(Guid organizationId, Guid documentId,
        ExpensePreviewCommand input, CancellationToken ct)
    {
        var facts = await source.ReadExpenseAsync(organizationId, documentId, ct);
        if (facts is null) return new(DocumentPreviewError.NotFound);
        if (facts.SpecialReviewRequired) return new(DocumentPreviewError.SpecialReviewRequired);
        if (facts.Validation is null || facts.Gross is not decimal gross || facts.Vat is not decimal vat)
            return new(DocumentPreviewError.ExpenseValidationUnavailable);
        var preview = ExpensePostingPreview.Build(facts.Validation, gross, vat, input.ExpenseAccount,
            input.PaymentAccount, input.DeductibleVat, input.PaymentConfirmed, input.VatConfirmed);
        return new(DocumentPreviewError.None, new(facts.Revision, ExpensePostingPreview.RuleVersion, preview));
    }
}

public sealed class PreviewLoanPosting(IDocumentPostingPreviewSource source, TimeProvider clock)
{
    public async Task<DocumentPreviewResult> ExecuteAsync(Guid organizationId, Guid documentId,
        LoanPreviewCommand input, CancellationToken ct)
    {
        var facts = await source.ReadLoanAsync(organizationId, documentId, ct);
        if (facts is null) return new(DocumentPreviewError.NotFound);
        if (facts.Revision != input.Revision) return new(DocumentPreviewError.StaleRevision);
        if (facts.Kind != "invoice" || facts.AnalysisState != "sorted" || facts.HasIncomeStatement ||
            facts.HintKind != facts.Kind || facts.Gross is not decimal gross || facts.InvoiceLines is null)
            return new(DocumentPreviewError.LoanValidationUnavailable);

        var now = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(clock.GetUtcNow(), "Europe/Stockholm");
        // Missing VAT remains unknown in storage. Zero is used only for the explicitly confirmed calculation.
        var validation = ExpenseDocumentValidation.Validate(facts.Kind, facts.DocumentDate, facts.Supplier,
            facts.Currency, gross, facts.Vat ?? (input.NoVatConfirmed ? 0m : null),
            false, facts.IsTestDocument, DateOnly.FromDateTime(now.DateTime));
        var preview = LoanPostingPreview.Build(validation, facts.InvoiceLines, gross, facts.Vat,
            input.LoanAccount, input.PaymentAccount, input.LoanConfirmed, input.PaymentConfirmed,
            input.NoVatConfirmed, input.FeeTreatmentConfirmed);
        return new(DocumentPreviewError.None, new(facts.Revision, LoanPostingPreview.RuleVersion, preview));
    }
}
