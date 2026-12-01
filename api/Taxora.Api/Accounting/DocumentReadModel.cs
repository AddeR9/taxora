using Taxora.Api.Data;

namespace Taxora.Api.Accounting;

// Shared read model for authorized portal endpoints. No access checks or writes
// belong here; callers retain their own organization and role restrictions.
internal static class DocumentReadModel
{
    private static PostingHint? ReadHint(AccountingDocument d) => DocumentAssessment.ReadHint(d);
    private static ExpenseValidationResult? ExpenseValidation(AccountingDocument d) =>
        DocumentAssessment.Evaluate(d).Validation;

    internal sealed record AllocationDetails(IReadOnlyList<LineAllocation> Choices, decimal BusinessAmount, decimal PrivateAmount);
    internal sealed record AllocationReadModel(IReadOnlyList<InvoiceLineReading> Lines, AllocationDetails? Allocation);
    internal sealed record FinancingReadModel(LoanBreakdown Breakdown, bool Confirmed, Guid? LoanId, LoanRegistrationProposal? Proposal);
    internal sealed record LeaseReadModel(string State, LeaseBreakdown? Breakdown, bool Confirmed, IReadOnlyList<InvoiceLineReading>? Lines);

    internal static AllocationReadModel? AllocationView(AccountingDocument d)
    {
        var hint = ReadHint(d);
        if (d.Kind is not ("receipt" or "invoice") || d.AnalysisState != "sorted" || d.Status != "needs_review" ||
            d.PostingJson != null || d.IncomeStatementJson != null || hint is null || hint.IsTestDocument ||
            hint.DocumentKind != d.Kind || d.Currency != "SEK" || d.GrossAmount is not decimal gross ||
            LeaseRules.IsLease(hint.Category,hint.InvoiceLines) || !InvoiceAllocationRules.NeedsAllocation(hint.InvoiceLines, hint.Category) ||
            InvoiceLineValidation.Assess(hint.InvoiceLines!.Lines.ToArray(), gross) is not { Reconciled: true }) return null;
        return new(hint.InvoiceLines.Lines, hint.Allocation is null ? null :
            new(hint.Allocation.Choices, hint.Allocation.BusinessAmount, hint.Allocation.PrivateAmount));
    }

    internal static LoanBreakdown? FinancingBreakdown(AccountingDocument d, PostingHint? hint)
    {
        if (d.Kind!="invoice" || d.AnalysisState!="sorted" || d.Status!="needs_review" ||
            d.PostingJson!=null || d.IncomeStatementJson!=null || d.PostingHintState!="done" ||
            hint is null || hint.IsTestDocument || hint.DocumentKind!=d.Kind || hint.Allocation!=null || LeaseRules.IsLease(hint.Category,hint.InvoiceLines) ||
            d.GrossAmount is not decimal gross || d.VatAmount is not (null or 0m)) return null;
        var today=DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow,"Europe/Stockholm").DateTime);
        // Missing VAT is permitted only to display a proposed split; the owner must explicitly confirm no VAT.
        var metadata=ExpenseDocumentValidation.Validate(d.Kind,d.DocumentDate,d.Supplier,d.Currency,gross,
            d.VatAmount??0m,false,hint.IsTestDocument,today);
        return metadata.IsStructurallyValid ? LoanPostingPreview.Breakdown(hint.InvoiceLines,gross) : null;
    }

    internal static FinancingReadModel? FinancingView(AccountingDocument d)
    {
        var hint=ReadHint(d);
        var split=FinancingBreakdown(d,hint);
        return split is null ? null : new(split, hint!.LoanConfirmation!=null,
            hint.LoanConfirmation?.LoanId, LoanRegistrationRules.Propose(d.Supplier,hint.LoanIdentity));
    }

    internal static LeaseReadModel? LeaseView(AccountingDocument d)
    {
        var hint=ReadHint(d);
        if(hint is null||hint.IsTestDocument||d.PostingJson!=null||d.IncomeStatementJson!=null||
            !LeaseRules.IsLease(hint.Category,hint.InvoiceLines)&&hint.ExpenseAccount!="5615")return null;
        var split=LeaseBreakdownFor(d,hint);
        return new(split is null?"special_review":"periodic",split,
            split!=null&&hint.LeaseConfirmation!=null,hint.InvoiceLines?.Lines);
    }

    internal static LeaseBreakdown? LeaseBreakdownFor(AccountingDocument d,PostingHint hint)
    {
        if(d.Kind!="invoice"||d.Status!="needs_review"||d.AnalysisState!="sorted"||d.PostingHintState!="done"||
            d.PostingJson!=null||d.IncomeStatementJson!=null||hint.IsTestDocument||hint.DocumentKind!="invoice"||
            hint.Allocation!=null||hint.LoanConfirmation!=null||d.GrossAmount is not decimal gross||
            !LeaseRules.IsLease(hint.Category,hint.InvoiceLines)||ExpenseValidation(d)?.IsStructurallyValid!=true)return null;
        return LeaseRules.Breakdown(hint.InvoiceLines,gross);
    }

    internal static DocumentCostResult CostAssessment(AccountingDocument d, DocumentAssessmentResult assessment,
        AllocationReadModel? allocation, FinancingReadModel? financing, LeaseReadModel? lease) =>
        DocumentCostPolicy.Evaluate(new(d.Revision,d.Kind,d.Status,d.AnalysisState,d.Currency,d.GrossAmount,
            !string.IsNullOrEmpty(d.IncomeStatementJson),assessment.LegacyExpenseCandidate,allocation is not null,
            allocation?.Allocation is { } a ? new(a.BusinessAmount,a.PrivateAmount) : null,
            financing?.Breakdown,financing?.Confirmed == true,lease is not null,lease?.Breakdown,lease?.Confirmed == true));

    internal static DocumentCostResult CostAssessment(AccountingDocument d) =>
        CostAssessment(d,DocumentAssessment.Evaluate(d),AllocationView(d),FinancingView(d),LeaseView(d));

    internal sealed record PortalView(Guid Revision, DocumentAssessmentResult Assessment,
        DocumentCostResult CostAssessment, DocumentDateView Dates, string? SupplierIdentity, string ReviewState);

    internal static PortalView Describe(AccountingDocument d, DocumentAssessmentResult assessment,
        DocumentCostResult costAssessment) =>
        new(d.Revision, assessment, costAssessment, DocumentAssessment.DescribeDates(d),
            DocumentAssessment.SupplierIdentity(d),
            DocumentAssessmentPolicy.ReviewState(d.Status,d.AnalysisState,d.PostingHintState,assessment.HasPosting));

    internal static PortalView Describe(AccountingDocument d)
    {
        var assessment = DocumentAssessment.Evaluate(d);
        return Describe(d, assessment, CostAssessment(d,assessment,AllocationView(d),FinancingView(d),LeaseView(d)));
    }
}
