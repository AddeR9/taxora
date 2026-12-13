using Taxora.Application.Accounting;
using Taxora.Domain.Accounting;

internal static class TaxiPayoutBankChecks
{
    private static void Check(bool value,string label)
    { if(!value) throw new Exception("Failed: "+label); }

    public static async Task RunAsync()
    {
        var org=Guid.NewGuid();
        var actor=Guid.NewGuid();
        var date=new DateOnly(2025,2,1);
        var origin=new TaxiIncomeReportOrigin(org,Guid.NewGuid(),Guid.NewGuid());
        var report=TaxiIncomeReportPolicy.FromAkarnet(origin,date,1060m,1000m,60m,0m).Report!;
        var expectation=new TaxiPayoutExpectation(origin,Guid.NewGuid(),810m,date,date.AddDays(6),"ref-123",true);
        var candidate=new TaxiSettlementCandidate(report,expectation);
        var request=new TaxiPayoutMatchRequest(org,actor,[candidate]);
        var row=new TaxiPayoutBankRow(org,Guid.NewGuid(),Guid.NewGuid(),810m,date.AddDays(1),
            "ref-123",true,true,"1931");
        var source=new Source(new(TaxiPayoutReadError.None,[row]));
        var result=await new FindTaxiPayouts(source).ExecuteAsync(request,default);
        Check(result.Error==TaxiPayoutReadError.None && result.Matches![0].Match.TransactionId==row.TransactionId &&
            result.Credits![0].LedgerAccount=="1931","bank mapping retained for secondary business account");
        Check(source.Request is { } read && read.OrganizationId==org && read.ActorId==actor &&
            read.Earliest==date && read.Latest==date.AddDays(6) && read.Amounts.SequenceEqual(new[]{810m}),
            "bounded organization-scoped read");

        async Task<TaxiPayoutMatchResult> WithRows(params TaxiPayoutBankRow[] rows) =>
            await new FindTaxiPayouts(new Source(new(TaxiPayoutReadError.None,rows))).ExecuteAsync(request,default);
        Check((await WithRows(row with {Description="Uber ref-123"})).Matches![0].Match.State==TaxiPayoutMatchState.NoMatch,
            "no substring/provider hint match");
        Check((await WithRows(row with {LedgerAccount=null})).Matches![0].Match.State==TaxiPayoutMatchState.Conflict,
            "unmapped bank account never suggested");
        Check((await WithRows(row with {Available=false})).Matches![0].Match.State==TaxiPayoutMatchState.Conflict,
            "prior bank claim or review not overridden");
        Check((await WithRows(row,row with {TransactionId=Guid.NewGuid(),BankAccountId=Guid.NewGuid()}))
            .Matches![0].Match.State==TaxiPayoutMatchState.Ambiguous,"competing bank accounts not arbitrarily selected");
        Check((await WithRows(row,row)).Error==TaxiPayoutReadError.IncompleteBankSnapshot,"duplicate storage row rejected");
        Check((await WithRows(row with {OrganizationId=Guid.NewGuid()})).Error==TaxiPayoutReadError.IncompleteBankSnapshot,
            "foreign bank source rejected");
        Check((await WithRows(row with {BookingDate=date.AddDays(7)})).Error==TaxiPayoutReadError.IncompleteBankSnapshot,
            "out-of-window bank result rejected");
        var denied=new FindTaxiPayouts(new Source(new(TaxiPayoutReadError.NotAuthorized)));
        Check((await denied.ExecuteAsync(request,default)).Error==TaxiPayoutReadError.NotAuthorized,
            "source authorization propagated");
        var unverified=new Source(new(TaxiPayoutReadError.None,[row]));
        Check((await new FindTaxiPayouts(unverified).ExecuteAsync(request with
            {Candidates=[candidate with {Expectation=expectation with {EvidenceVerified=false}}]},default))
            .Error==TaxiPayoutReadError.InvalidRequest && unverified.Request==null,
            "unverified payout does not initiate a bank read");
        Console.WriteLine("Taxi payout bank source boundary checks passed.");
    }

    private sealed class Source(TaxiPayoutBankResult result):ITaxiPayoutBankSource
    {
        public TaxiPayoutBankRequest? Request { get; private set; }
        public Task<TaxiPayoutBankResult> ReadAsync(TaxiPayoutBankRequest request,CancellationToken ct)
        { Request=request; return Task.FromResult(result); }
    }
}
