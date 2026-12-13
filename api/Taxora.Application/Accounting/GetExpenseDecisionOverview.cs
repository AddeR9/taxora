using Taxora.Domain.Accounting;

namespace Taxora.Application.Accounting;

// Presentation-oriented result, never permission to book. Distinguish genuine
// document exceptions from waiting, shared settings and system limitations.
public enum ExpenseDecisionState
{
    Unavailable, Excluded, Processing, WaitingForPayment, DocumentReview,
    SystemReview, OutsidePilot, PreviewReady, Booked, Reversed
}
public enum ExpenseDecisionIssue
{
    DocumentFactsMissing, PaymentNotEstablished, AccountingProfileMissing,
    BankAccountMappingMissing, PaymentSourceUnresolved, VatEvidenceUnresolved,
    OrdinaryExpenseUnresolved, PriorRecognitionUnresolved, FiscalPeriodUnavailable,
    ConflictingEvidence, UnsupportedTreatment, SystemReviewRequired, BankPostingUnavailable
}
public enum ExpenseSetupKind { AccountingProfile, BankAccountMapping }
public sealed record ExpenseSetupItem(ExpenseSetupKind Kind, Guid ScopeId);
public sealed record ExpenseDecisionItem(Guid DocumentId, Guid? DocumentRevision, ExpenseDecisionState State,
    IReadOnlyList<ExpenseDecisionIssue> Issues, Guid? JournalEntryId, long? RegistrationNumber,
    Guid? ReversalId, Guid? ReplacementId);
public sealed record ExpenseDecisionCount(ExpenseDecisionState State,int Count);
public sealed record ExpenseDecisionOverview(IReadOnlyList<ExpenseDecisionItem> Items,
    IReadOnlyList<ExpenseDecisionCount> Counts, IReadOnlyList<ExpenseSetupItem> SharedSetup);
public sealed record ExpenseDecisionResult(CashExpenseReadinessError Error, ExpenseDecisionOverview? Overview = null);

public sealed class GetExpenseDecisionOverview(GetCashExpenseReadiness readiness)
{
    public async Task<ExpenseDecisionResult> ExecuteAsync(GetCashExpenseReadinessRequest request,CancellationToken ct)
    {
        var result=await readiness.ExecuteAsync(request,ct);
        return result.Error==CashExpenseReadinessError.None && result.Items is not null
            ? new(result.Error,ExpenseDecisionProjection.Project(result.Items))
            : new(result.Error);
    }
}

public static class ExpenseDecisionProjection
{
    public static ExpenseDecisionOverview Project(IReadOnlyList<CashExpenseReadinessItem> source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var setup=new HashSet<ExpenseSetupItem>();
        var items=new List<ExpenseDecisionItem>(source.Count);
        foreach(var item in source)
        {
            var issues=new HashSet<ExpenseDecisionIssue>();
            // History and terminal states always take precedence over draft hints.
            var state=item.State switch
            {
                CashExpenseReadinessState.NotFound=>ExpenseDecisionState.Unavailable,
                CashExpenseReadinessState.Excluded=>ExpenseDecisionState.Excluded,
                CashExpenseReadinessState.Processing=>ExpenseDecisionState.Processing,
                CashExpenseReadinessState.AwaitingPayment=>ExpenseDecisionState.WaitingForPayment,
                CashExpenseReadinessState.NeedsEvidence=>ExpenseDecisionState.DocumentReview,
                CashExpenseReadinessState.Booked=>ExpenseDecisionState.Booked,
                CashExpenseReadinessState.Reversed=>ExpenseDecisionState.Reversed,
                CashExpenseReadinessState.OutsidePilot=>ExpenseDecisionState.OutsidePilot,
                _=>ExpenseDecisionState.SystemReview
            };

            if(state is ExpenseDecisionState.WaitingForPayment or ExpenseDecisionState.DocumentReview)
                issues.Add(state==ExpenseDecisionState.WaitingForPayment ? ExpenseDecisionIssue.PaymentNotEstablished :
                    ExpenseDecisionIssue.DocumentFactsMissing);

            // Never project setup tasks from excluded, booked, reversed,
            // inaccessible or still-processing documents.
            if(item.State is CashExpenseReadinessState.EvidenceComplete or CashExpenseReadinessState.SystemReview or
                CashExpenseReadinessState.OutsidePilot)
            {
                if(item.Reason is CashExpenseReadinessReason.MissingFiscalPeriod or CashExpenseReadinessReason.LockedFiscalPeriod)
                    issues.Add(ExpenseDecisionIssue.FiscalPeriodUnavailable);
                if(item.Reason==CashExpenseReadinessReason.BankLinkedPayment)
                    issues.Add(ExpenseDecisionIssue.BankPostingUnavailable);
                else if(item.State==CashExpenseReadinessState.OutsidePilot)
                    issues.Add(ExpenseDecisionIssue.UnsupportedTreatment);

                if(item.PaymentAccount is {State:PaymentAccountSuggestionState.NeedsMapping,
                    BankAccountId:Guid account} && account!=Guid.Empty)
                {
                    issues.Add(ExpenseDecisionIssue.BankAccountMappingMissing);
                    setup.Add(new(ExpenseSetupKind.BankAccountMapping,account));
                }
                else if(item.PaymentAccount is {State:PaymentAccountSuggestionState.Unknown or
                    PaymentAccountSuggestionState.Ambiguous or PaymentAccountSuggestionState.Suggested})
                    issues.Add(ExpenseDecisionIssue.PaymentSourceUnresolved);

                if(item.VatAssessment is {State:TaxiVatState.Conflict})
                    issues.Add(ExpenseDecisionIssue.ConflictingEvidence);
                else if(item.VatAssessment is {State:TaxiVatState.OutsidePilot})
                    issues.Add(ExpenseDecisionIssue.UnsupportedTreatment);
                else if(item.VatAssessment is {State:TaxiVatState.NeedsEvidence})
                    issues.Add(ExpenseDecisionIssue.VatEvidenceUnresolved);

                if(item.Treatment is { } treatment)
                {
                    if(item.PaymentAccount is {State:PaymentAccountSuggestionState.Mapped,SuggestedAccount:string mapped} &&
                        treatment.PaymentAccount is string verifiedAccount && mapped!=verifiedAccount)
                        issues.Add(ExpenseDecisionIssue.ConflictingEvidence);
                    if(treatment.State is CashExpenseTreatmentState.Conflict or CashExpenseTreatmentState.InvalidContext)
                        issues.Add(ExpenseDecisionIssue.ConflictingEvidence);
                    else if(treatment.State==CashExpenseTreatmentState.Unsupported)
                        issues.Add(ExpenseDecisionIssue.UnsupportedTreatment);
                    else if(treatment.State==CashExpenseTreatmentState.Unresolved)
                    {
                        foreach(var missing in treatment.Issues)
                        {
                            switch(missing)
                            {
                                case CashExpenseTreatmentIssue.AccountingMethod:
                                    issues.Add(ExpenseDecisionIssue.AccountingProfileMissing);
                                    if(item.FiscalYearId is Guid year && year!=Guid.Empty)
                                        setup.Add(new(ExpenseSetupKind.AccountingProfile,year));
                                    break;
                                case CashExpenseTreatmentIssue.OrdinaryExpense:
                                    issues.Add(ExpenseDecisionIssue.OrdinaryExpenseUnresolved);break;
                                case CashExpenseTreatmentIssue.PriorRecognition:
                                    issues.Add(ExpenseDecisionIssue.PriorRecognitionUnresolved);break;
                                case CashExpenseTreatmentIssue.PaymentAccount:
                                    issues.Add(ExpenseDecisionIssue.PaymentSourceUnresolved);break;
                                case CashExpenseTreatmentIssue.DeductibleVat:
                                    issues.Add(ExpenseDecisionIssue.VatEvidenceUnresolved);break;
                                default:
                                    issues.Add(ExpenseDecisionIssue.SystemReviewRequired);break;
                            }
                        }
                    }
                    // A preview is not a ledger entry; all independent assessments
                    // must agree. Bank-linked cases remain outside the writer.
                    else if(item.State==CashExpenseReadinessState.EvidenceComplete &&
                        treatment.State==CashExpenseTreatmentState.Resolved &&
                        treatment.Issues.Count==0 && treatment.PreviewLines is {Count:>=2} &&
                        treatment.DeductibleVat is decimal deduction &&
                        item.VatAssessment is {State:TaxiVatState.Assessed,DeductibleVat:decimal vat} &&
                        deduction==vat && item.PaymentAccount?.State is not
                            (PaymentAccountSuggestionState.Unknown or PaymentAccountSuggestionState.Ambiguous or
                             PaymentAccountSuggestionState.NeedsMapping or PaymentAccountSuggestionState.Unsupported) &&
                        issues.Count==0)
                        state=ExpenseDecisionState.PreviewReady;
                    else if(treatment.State==CashExpenseTreatmentState.Resolved &&
                        item.VatAssessment is {State:TaxiVatState.Assessed} assessed &&
                        treatment.DeductibleVat!=assessed.DeductibleVat)
                        issues.Add(ExpenseDecisionIssue.ConflictingEvidence);
                }
                if(state==ExpenseDecisionState.SystemReview && issues.Count==0)
                    issues.Add(ExpenseDecisionIssue.SystemReviewRequired);
            }

            items.Add(new(item.DocumentId,item.DocumentRevision,state,
                Array.AsReadOnly(issues.OrderBy(i=>i).ToArray()),item.JournalEntryId,
                item.RegistrationNumber,item.ReversalId,item.ReplacementId));
        }
        var counts=items.GroupBy(i=>i.State).OrderBy(g=>g.Key)
            .Select(g=>new ExpenseDecisionCount(g.Key,g.Count())).ToArray();
        return new(items.AsReadOnly(),Array.AsReadOnly(counts),
            Array.AsReadOnly(setup.OrderBy(s=>s.Kind).ThenBy(s=>s.ScopeId).ToArray()));
    }
}
