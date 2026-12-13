using Taxora.Api.Accounting;
using Taxora.Api.Data;
using Taxora.Domain.Payments;

namespace Taxora.Infrastructure.Persistence.Accounting;

// Shared structural source checks for the readiness read and definitive writer.
// They do not prove deductibility, account ownership or absence of prior
// recognition in other systems; those remain explicit admission requirements.
internal static class CashExpenseAdmissionEvidence
{
    internal static bool IsOrdinaryDocument(AccountingDocument doc) =>
        doc.Kind is ("receipt" or "invoice") && doc.Status == "needs_review" &&
        doc.ExcludedAt == null && doc.ReviewedAt == null && doc.PostingJson == null &&
        doc.IncomeStatementJson == null && doc.Currency == "SEK" && doc.AnalysisState == "sorted" &&
        doc.PostingHintState == "done" && OwnerCategoryOverride.Describe(doc) is not null &&
        DocumentAssessment.ReadHint(doc)?.ExpenseAccount is string account &&
        ExpensePostingPolicy.IsExpenseAccount(account) &&
        doc.GrossAmount is decimal gross && ExpensePostingPolicy.IsValidMoney(gross) && gross > 0m &&
        doc.VatAmount is decimal vat && ExpensePostingPolicy.IsValidMoney(vat) &&
        ExpensePostingPolicy.HasValidSourceBounds(gross,vat) && doc.DocumentDate is not null &&
        DocumentAssessment.Evaluate(doc).Validation?.IsStructurallyValid == true;

    internal static bool IsFullManualSettlement(AccountingDocument doc, PaymentAllocationRecord allocation,
        PaymentRecord payment, SettlementDocumentRecord snapshot, DateOnly today) =>
        allocation.OrganizationId == doc.OrganizationId && payment.OrganizationId == doc.OrganizationId &&
        snapshot.OrganizationId == doc.OrganizationId && snapshot.DocumentId == doc.Id &&
        allocation.ReleasedAt == null && allocation.PaymentId == payment.Id &&
        allocation.DocumentId == doc.Id && allocation.DocumentRevision == doc.Revision &&
        allocation.Direction == (int)PaymentDirection.Outgoing && payment.Direction == allocation.Direction &&
        snapshot.Direction == allocation.Direction && snapshot.Revision == doc.Revision &&
        allocation.Amount == doc.GrossAmount && payment.Amount == doc.GrossAmount &&
        snapshot.GrossAmount == doc.GrossAmount && payment.EvidenceId == payment.Id &&
        doc.DocumentDate is DateOnly date && payment.PaymentDate >= date && payment.PaymentDate <= today;

    internal static DateOnly Today(DateTimeOffset now) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(now, "Europe/Stockholm").DateTime);
}
