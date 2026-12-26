using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Data;
using Taxora.Application.Documents;
using Taxora.Infrastructure.Persistence.Accounting;
using static Taxora.Infrastructure.Persistence.Documents.AgencyDocumentQueries;

namespace Taxora.Infrastructure.Persistence.Documents;

public sealed class EfExpenseApprovalStore(TaxoraDb db) : IExpenseApprovalStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private IQueryable<AccountingDocument> Target(Guid userId, Guid organizationId, Guid agencyId,
        Guid documentId, Guid revision) =>
        WriterScope(db, userId, organizationId, agencyId).Where(d => d.Id == documentId &&
            d.Revision == revision && d.Status == "reviewed" && d.AnalysisState != "manual_akarnet" &&
            d.IncomeStatementJson == null && d.AnalysisState != "income_review" && d.PostingJson == null &&
            d.PostingHintState != "queued" && d.PostingHintState != "processing" && d.Period != null &&
            d.Currency == "SEK" && (d.Kind == "receipt" || d.Kind == "invoice"));

    public Task<Guid?> FindWriterAgencyAsync(Guid userId, Guid organizationId, CancellationToken ct) =>
        WriterAgency(db, userId, organizationId, ct);

    public async Task<ApprovalDocumentFacts?> ReadAsync(Guid userId, Guid organizationId, Guid agencyId,
        Guid documentId, Guid revision, CancellationToken ct)
    {
        var doc = await Target(userId, organizationId, agencyId, documentId, revision).AsNoTracking().FirstOrDefaultAsync(ct);
        if (doc is null) return null;
        PostingHint? hint = null;
        var invalid = false;
        if (doc.PostingHintsJson is not null)
        {
            try { hint = JsonSerializer.Deserialize<PostingHint>(doc.PostingHintsJson, JsonOptions); }
            catch (JsonException) { invalid = true; }
        }
        var lease = hint is not null && (LeaseRules.IsLease(hint.Category, hint.InvoiceLines) || hint.ExpenseAccount == "5615");
        return new(doc.GrossAmount, doc.VatAmount, invalid, lease, hint?.InvoiceLines, hint?.LeaseConfirmation is not null);
    }

    public async Task<ApproveExpenseError> SaveAsync(Guid organizationId, Guid documentId, Guid revision,
        ExpenseApproval approval, CancellationToken ct)
    {
        // Preserve the approved proposal JSON contract.
        var posting = JsonSerializer.Serialize(approval, JsonOptions);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var target = Target(approval.ApprovedBy, organizationId, approval.AgencyId, documentId, revision);
        var doc = await target.AsNoTracking().FirstOrDefaultAsync(ct);
        if (doc is null) return ApproveExpenseError.WriteConflict;
        var count = await target
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.PostingJson, posting)
                .SetProperty(d => d.Revision, Guid.NewGuid()), ct);
        if (count != 1) return ApproveExpenseError.WriteConflict;
        var category = DocumentAssessment.ReadHint(doc)?.Category;
        var outcome = await DocumentVerificationWriter.ApplyAsync(db, new(organizationId, documentId, doc.Kind, doc.DocumentDate,
            doc.Supplier, category is null ? null : ExpenseCategoryPolicy.ManualLabels.GetValueOrDefault(category),
            approval.Lines, approval.PaymentAccount, null, approval.ApprovedBy, approval.AgencyId, "agency_posting"),
            approval.ApprovedAt, ct);
        if (outcome.Result == DocumentVerificationWriter.Result.PeriodLocked) return ApproveExpenseError.PeriodLocked;
        await tx.CommitAsync(ct);
        return ApproveExpenseError.None;
    }
}
