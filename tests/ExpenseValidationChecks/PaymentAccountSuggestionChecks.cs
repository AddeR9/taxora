using Taxora.Domain.Accounting;

internal static class PaymentAccountSuggestionChecks
{
    private static void Check(bool value,string name)
    { if (!value) throw new Exception("Failed: "+name); }

    public static void Run()
    {
        var account=Guid.NewGuid();var link=Guid.NewGuid();var transaction=Guid.NewGuid();
        PaymentAccountSuggestion Assess(string kind,string? legalForm,int count) =>
            PaymentAccountSuggestionPolicy.FromMatchedBankAccount(kind,legalForm,count,account,link,transaction);
        var business=Assess("business","sole_proprietorship",1);
        Check(business.State==PaymentAccountSuggestionState.Suggested && business.SuggestedAccount=="1930" &&
            business.BankAccountId==account && business.BankLinkId==link && business.BankTransactionId==transaction,
            "single classified business account produces traceable suggestion");
        Check(Assess("business","sole_proprietorship",2).State==PaymentAccountSuggestionState.NeedsMapping &&
            Assess("business","sole_proprietorship",2).SuggestedAccount==null,"multiple business accounts need mapping");
        Check(Assess("private","sole_proprietorship",0).SuggestedAccount=="2018","sole trader private payment suggestion");
        Check(Assess("private","limited_company",0).SuggestedAccount==null &&
            Assess("private",null,0).SuggestedAccount==null,"no sole-trader account for unknown or company legal form");
        Check(Assess("mixed","sole_proprietorship",1).State==PaymentAccountSuggestionState.Ambiguous &&
            Assess("mixed","sole_proprietorship",1).SuggestedAccount==null,"mixed account not guessed");
        Check(Assess("cash","sole_proprietorship",0).SuggestedAccount==null,"bank classification cannot establish cash payment");
        Check(PaymentAccountSuggestionPolicy.FromMatchedBankAccount("business","sole_proprietorship",1,
            account,Guid.Empty,transaction).State==PaymentAccountSuggestionState.Unknown,"missing source rejected");
        Console.WriteLine("Payment account suggestion checks passed.");
    }
}
