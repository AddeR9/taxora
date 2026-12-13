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
        Check(business.State==PaymentAccountSuggestionState.NeedsMapping && business.SuggestedAccount==null &&
            business.BankAccountId==account && business.BankLinkId==link && business.BankTransactionId==transaction,
            "single classified business account does not guess 1930");
        var mapping=new BankLedgerMapping(Guid.NewGuid(),Guid.NewGuid(),account,"1932",Guid.NewGuid(),DateTimeOffset.UtcNow);
        var mapped=PaymentAccountSuggestionPolicy.FromMatchedBankAccount("business","sole_proprietorship",2,account,link,transaction,mapping);
        Check(mapped.State==PaymentAccountSuggestionState.Mapped && mapped.SuggestedAccount=="1932" &&
            mapped.MappingId==mapping.Id,"explicit mapping supersedes account count");
        Check(PaymentAccountSuggestionPolicy.FromMatchedBankAccount("business","sole_proprietorship",2,account,link,transaction,
            mapping with {BankAccountId=Guid.NewGuid()}).SuggestedAccount==null,"foreign account mapping rejected");
        Check(BankLedgerMapping.IsSupportedAccount("1930") && BankLedgerMapping.IsSupportedAccount("1939") &&
            !BankLedgerMapping.IsSupportedAccount("1910") && !BankLedgerMapping.IsSupportedAccount("2018") &&
            !BankLedgerMapping.IsSupportedAccount("193x"),"narrow mapping range");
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
