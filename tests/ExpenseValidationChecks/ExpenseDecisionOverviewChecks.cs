using Taxora.Application.Accounting;
using Taxora.Domain.Accounting;
using Taxora.Api.Accounting;

internal static class ExpenseDecisionOverviewChecks
{
    private static void Check(bool value,string label)
    { if(!value) throw new Exception("Failed: "+label); }

    public static void Run()
    {
        var year=Guid.NewGuid();
        var bank=Guid.NewGuid();
        CashExpenseReadinessItem Item(CashExpenseReadinessState state,CashExpenseReadinessReason reason)=>
            new(Guid.NewGuid(),Guid.NewGuid(),state,reason,FiscalYearId:year);
        var manual=Item(CashExpenseReadinessState.EvidenceComplete,
            CashExpenseReadinessReason.AccountingTreatmentNotEstablished) with
        {
            Treatment=new(CashExpenseTreatmentState.Unresolved,
                new[]{CashExpenseTreatmentIssue.AccountingMethod,CashExpenseTreatmentIssue.DeductibleVat,
                    CashExpenseTreatmentIssue.PriorRecognition,CashExpenseTreatmentIssue.PaymentAccount}),
            VatAssessment=new(TaxiVatState.NeedsEvidence,new[]{TaxiVatIssue.SourceDocument}),
            PaymentAccount=new(PaymentAccountSuggestionState.Unknown,PaymentAccountSuggestionReason.NoPaymentSource)
        };
        var bankLinked=Item(CashExpenseReadinessState.OutsidePilot,CashExpenseReadinessReason.BankLinkedPayment) with
        {
            PaymentAccount=new(PaymentAccountSuggestionState.NeedsMapping,
                PaymentAccountSuggestionReason.MissingMapping,BankAccountId:bank)
        };
        var booked=manual with {DocumentId=Guid.NewGuid(),State=CashExpenseReadinessState.Booked,
            Reason=CashExpenseReadinessReason.DefinitiveEntry,JournalEntryId=Guid.NewGuid(),RegistrationNumber=12};
        var reversed=booked with {DocumentId=Guid.NewGuid(),State=CashExpenseReadinessState.Reversed,
            Reason=CashExpenseReadinessReason.DefinitiveReversal,ReversalId=Guid.NewGuid()};
        var all=new[]{manual,manual with {DocumentId=Guid.NewGuid()},bankLinked,
            bankLinked with {DocumentId=Guid.NewGuid()},booked,reversed,
            Item(CashExpenseReadinessState.Processing,CashExpenseReadinessReason.AnalysisPending),
            Item(CashExpenseReadinessState.AwaitingPayment,CashExpenseReadinessReason.NoConfirmedPayment),
            Item(CashExpenseReadinessState.NeedsEvidence,CashExpenseReadinessReason.MissingDocumentFacts),
            Item(CashExpenseReadinessState.Excluded,CashExpenseReadinessReason.ExcludedDocument),
            Item(CashExpenseReadinessState.NotFound,CashExpenseReadinessReason.MissingOrInaccessibleDocument)};
        var result=ExpenseDecisionProjection.Project(all);
        Check(result.Items.Select(i=>i.DocumentId).SequenceEqual(all.Select(i=>i.DocumentId)) &&
            result.Counts.Sum(c=>c.Count)==all.Length,"preserves selection order and complete count");
        Check(result.SharedSetup.Count==2 &&
            result.SharedSetup.Contains(new(ExpenseSetupKind.AccountingProfile,year)) &&
            result.SharedSetup.Contains(new(ExpenseSetupKind.BankAccountMapping,bank)),
            "shared year and bank setup deduplicated across documents");
        Check(result.Items[0].State==ExpenseDecisionState.SystemReview &&
            result.Items[0].Issues.Count(i=>i==ExpenseDecisionIssue.VatEvidenceUnresolved)==1 &&
            result.Items[0].Issues.Count(i=>i==ExpenseDecisionIssue.PaymentSourceUnresolved)==1,
            "system gaps do not become repeated customer document prompts");
        Check(result.Items[2].State==ExpenseDecisionState.OutsidePilot &&
            result.Items[2].Issues.Contains(ExpenseDecisionIssue.BankPostingUnavailable),
            "mapping alone cannot activate bank posting");
        Check(result.Items[4].State==ExpenseDecisionState.Booked && result.Items[4].Issues.Count==0 &&
            result.Items[4].JournalEntryId==booked.JournalEntryId && result.Items[4].RegistrationNumber==12 &&
            result.Items[5].State==ExpenseDecisionState.Reversed && result.Items[5].Issues.Count==0 &&
            result.Items[5].ReversalId==reversed.ReversalId,"immutable history takes precedence");
        Check(result.Items[6].State==ExpenseDecisionState.Processing &&
            result.Items[6].Issues.Count==0 &&
            result.Items[7].State==ExpenseDecisionState.WaitingForPayment &&
            result.Items[8].State==ExpenseDecisionState.DocumentReview &&
            result.Items[9].State==ExpenseDecisionState.Excluded &&
            result.Items[10].State==ExpenseDecisionState.Unavailable,"separate passive, review and terminal states");

        var resolved=manual with
        {
            PaymentAccount=null,
            Treatment=new(CashExpenseTreatmentState.Resolved,Array.Empty<CashExpenseTreatmentIssue>(),
                "1930",20m,new[]{Guid.NewGuid()},
                new[]{new ExpenseDraftLine("5613",80m,0m),new ExpenseDraftLine("2641",20m,0m),
                    new ExpenseDraftLine("1930",0m,100m)}),
            VatAssessment=new(TaxiVatState.Assessed,Array.Empty<TaxiVatIssue>(),20m)
        };
        ExpenseDecisionItem Project(CashExpenseReadinessItem item)=>ExpenseDecisionProjection.Project(new[]{item}).Items.Single();
        Check(Project(resolved).State==ExpenseDecisionState.PreviewReady,
            "consistent resolved facts are preview-ready, never booked");
        var conflict=Project(resolved with {VatAssessment=new(TaxiVatState.Assessed,Array.Empty<TaxiVatIssue>(),0m)});
        Check(conflict.State==ExpenseDecisionState.SystemReview &&
            conflict.Issues.Contains(ExpenseDecisionIssue.ConflictingEvidence),"contradictory VAT blocks preview");
        Check(Project(resolved with {VatAssessment=null}).State==ExpenseDecisionState.SystemReview,
            "missing independent VAT assessment blocks preview");
        var accountConflict=Project(resolved with {PaymentAccount=new(PaymentAccountSuggestionState.Mapped,
            PaymentAccountSuggestionReason.ConfiguredMapping,"1932",BankAccountId:bank,MappingId:Guid.NewGuid())});
        Check(accountConflict.State==ExpenseDecisionState.SystemReview &&
            accountConflict.Issues.Contains(ExpenseDecisionIssue.ConflictingEvidence),
            "saved account mapping and verified treatment must agree");
        Check(Project(resolved with {State=CashExpenseReadinessState.OutsidePilot,
            Reason=CashExpenseReadinessReason.BankLinkedPayment}).State==ExpenseDecisionState.OutsidePilot,
            "resolved preview does not bypass unsupported writer");
        Check(ExpenseDecisionProjection.Project(Array.Empty<CashExpenseReadinessItem>()).Items.Count==0,
            "empty projection safe");
        Console.WriteLine("Expense decision overview checks passed.");
    }
}
