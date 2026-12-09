using Taxora.Api.Data;

namespace Taxora.Api.Accounting;

public static class OwnerCategoryOverride
{
    public sealed record OptionView(string Category, IReadOnlyList<string> AllowedCategories, bool IsManuallyCorrected);

    public static OptionView? Describe(AccountingDocument doc)
    {
        if (doc.Kind is not ("receipt" or "invoice") || doc.Status != "needs_review" ||
            doc.AnalysisState != "sorted" || doc.PostingHintState != "done" || doc.ExcludedAt != null ||
            doc.PostingJson != null || doc.IncomeStatementJson != null || doc.ReviewedAt != null ||
            doc.Currency != "SEK" || doc.GrossAmount is not > 0m || doc.Revision == Guid.Empty)
            return null;
        var hint = DocumentAssessment.ReadHint(doc);
        if (hint is null || hint.DocumentKind != doc.Kind ||
            !OwnerCategoryPolicy.CanChange(hint.Category, hint.ExpenseAccount, hint.InvoiceLines,
                hint.Allocation != null || hint.LoanConfirmation != null || hint.LeaseConfirmation != null ||
                hint.LoanIdentity != null, hint.IsTestDocument))
            return null;
        if (hint.InvoiceLines is { } lines &&
            InvoiceLineValidation.Assess(lines.Lines.ToArray(), doc.GrossAmount) is not { Reconciled: true })
            return null;
        return new(hint.Category, OwnerCategoryPolicy.Categories, hint.OwnerCategoryCorrection != null);
    }

    public static PostingHint? Apply(AccountingDocument doc, string? category, Guid actor, DateTimeOffset now)
    {
        if (Describe(doc) is null || !OwnerCategoryPolicy.IsSupported(category) ||
            actor == Guid.Empty || now == default) return null;
        var hint = DocumentAssessment.ReadHint(doc)!;
        if (hint.Category == category) return hint;
        return hint with
        {
            Category = category!,
            ExpenseAccount = ExpenseCategoryPolicy.SuggestedAccount(category),
            OwnerCategoryCorrection = new(hint.OwnerCategoryCorrection?.OriginalCategory ?? hint.Category,
                hint.OwnerCategoryCorrection is { } previous ? previous.OriginalAccount : hint.ExpenseAccount,
                actor, now)
        };
    }
}
