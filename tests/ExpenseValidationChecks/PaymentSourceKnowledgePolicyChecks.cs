using Taxora.Domain.Accounting;

internal static class PaymentSourceKnowledgePolicyChecks
{
    private static void Check(bool value,string label)
    { if (!value) throw new Exception("Failed: "+label); }

    public static void Run()
    {
        var bank=new PaymentSourceObservation(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),1,"business",true);
        PaymentSourceKnowledge Assess(params PaymentSourceObservation[] evidence) =>
            PaymentSourceKnowledgePolicy.Assess("sole_proprietorship",evidence);
        Check(Assess().State==PaymentSourceKnowledgeState.Unresolved &&
            Assess().SuggestedPaymentAccount==null,"manual payment alone cannot establish cash or bank account");
        var company=Assess(bank);
        Check(company.Kind==PaymentSourceKind.BusinessBank &&
            company.BankAccountId==bank.BankAccountId && company.LinkId==bank.LinkId &&
            company.Reason==PaymentSourceKnowledgeReason.BusinessAccountMappingRequired &&
            company.SuggestedPaymentAccount==null,"company bank needs exact reusable ledger mapping");
        var own=Assess(bank with {AccountKind="private"});
        Check(own.Kind==PaymentSourceKind.PrivateBank && own.SuggestedPaymentAccount=="2018" &&
            own.Reason==PaymentSourceKnowledgeReason.PrivateContributionCandidate,
            "private payment is only a sole proprietor contribution candidate");
        Check(PaymentSourceKnowledgePolicy.Assess("limited_company",[bank with {AccountKind="private"}])
            .SuggestedPaymentAccount==null,"no sole proprietor account suggestion for a company");
        Check(PaymentSourceKnowledgePolicy.Assess(null,[bank with {AccountKind="private"}])
            .SuggestedPaymentAccount==null,"unknown legal form never defaults");
        Check(Assess(bank with {AccountKind="mixed"}).SuggestedPaymentAccount==null,
            "mixed account requires treatment, not assumed business account");
        Check(Assess(bank,bank with {BankAccountId=Guid.NewGuid(),LinkId=Guid.NewGuid()}).Reason==
            PaymentSourceKnowledgeReason.AmbiguousBankAccount,"multiple matches not collapsed");
        Check(Assess(bank with {CurrentAndFull=false}).State==PaymentSourceKnowledgeState.RequiresReview &&
            Assess(bank with {ReviewVersion=0}).SuggestedPaymentAccount==null &&
            Assess(bank with {BankAccountId=Guid.Empty}).BankAccountId==null,
            "stale partial or unowned evidence fails closed");
        Check(Assess(bank with {AccountKind="unknown"}).State==PaymentSourceKnowledgeState.RequiresReview,
            "unrecognized account kind fails closed");
        Console.WriteLine("Payment source knowledge policy checks passed.");
    }
}
