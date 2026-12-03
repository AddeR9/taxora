using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Data;
using Taxora.Application.Documents;

namespace Taxora.Infrastructure.Persistence.Documents;

public sealed class EfDocumentPostingPreviewSource(TaxoraDb db) : IDocumentPostingPreviewSource
{
    private IQueryable<AccountingDocument> Available(Guid organizationId, Guid documentId) =>
        db.AccountingDocuments.AsNoTracking().Where(d => d.Id == documentId &&
            d.OrganizationId == organizationId && d.ExcludedAt == null && d.PostingJson == null);

    public async Task<ExpensePreviewFacts?> ReadExpenseAsync(Guid organizationId, Guid documentId, CancellationToken ct)
    {
        var doc = await Available(organizationId, documentId).FirstOrDefaultAsync(ct);
        if (doc is null) return null;
        var special = DocumentReadModel.LeaseView(doc) is not null ||
            DocumentReadModel.AllocationView(doc) is not null ||
            DocumentAssessment.ReadHint(doc)?.InvoiceLines?.Lines.Any(l => l.Nature is "loan_principal" or "asset_installment") == true;
        return new(doc.Revision, special, special ? null : DocumentAssessment.Evaluate(doc).Validation,
            doc.GrossAmount, doc.VatAmount);
    }

    public async Task<LoanPreviewFacts?> ReadLoanAsync(Guid organizationId, Guid documentId, CancellationToken ct)
    {
        var doc = await Available(organizationId, documentId).Where(d => d.Status == "needs_review").FirstOrDefaultAsync(ct);
        if (doc is null) return null;
        var hint = DocumentAssessment.ReadHint(doc);
        return new(doc.Revision, doc.Kind, doc.AnalysisState, doc.IncomeStatementJson != null,
            doc.DocumentDate, doc.Supplier, doc.Currency, doc.GrossAmount, doc.VatAmount,
            hint?.DocumentKind, hint?.IsTestDocument == true, hint?.InvoiceLines);
    }
}
