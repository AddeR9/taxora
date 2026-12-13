using Taxora.Api.Accounting;
using Taxora.Application.Accounting;
using Taxora.Domain.Accounting;

internal static class PrepareTaxiSettlementChecks
{
    private static void Check(bool ok,string label)
    { if(!ok) throw new Exception("Failed: "+label); }

    public static async Task RunAsync()
    {
        var org=Guid.NewGuid();var actor=Guid.NewGuid();var date=new DateOnly(2025,2,1);
        var origin=new TaxiIncomeReportOrigin(org,Guid.NewGuid(),Guid.NewGuid());
        var report=TaxiIncomeReportPolicy.FromAkarnet(origin,date,1060m,1000m,60m,0m).Report!;
        TaxiIncomeIdentity Identity(TaxiIncomeEventKind kind)=>new(Guid.NewGuid(),origin,
            new(TaxiIncomeProvider.Akarnet,"test-account",kind,Guid.NewGuid().ToString("N")),Guid.NewGuid());
        var collection=Identity(TaxiIncomeEventKind.IntermediaryCollection);
        var fee=Identity(TaxiIncomeEventKind.DomesticFeeOffset);
        var payout=Identity(TaxiIncomeEventKind.Payout);
        TaxiIncomeEventFacts Facts(TaxiIncomeIdentity i,decimal amount,decimal vat,string account)=>
            new(origin,i.Id,i.EvidenceId,i.Key.Kind,date,amount,vat,account,"1580",
                CashMethodVerified:null,TreatmentVerified:true,NoPriorRecognition:true,DistinctEventVerified:true,AccountsVerified:true);
        var reservation=Guid.NewGuid();
        var request=new TaxiSettlementPreparationRequest(org,actor,reservation,report,
            Facts(collection,1060m,60m,"3043"),Facts(fee,250m,50m,"6050"),Facts(payout,810m,0m,"1931"));
        var credit=new TaxiBankCredit(org,Guid.NewGuid(),Guid.NewGuid(),810m,date,"test-reference",false,true,"1931");
        var evidence=new TaxiPayoutEvidenceSnapshot(reservation,origin,report.Provider,payout.Id,payout.EvidenceId,credit,
            new(origin,payout.Id,810m,date,date,"test-reference",true));
        var period=new TaxiIncomePeriodEvidence(org,Guid.NewGuid(),Guid.NewGuid(),date.Year,date.Month,true);
        var context=new TaxiSettlementContext(evidence,[collection,fee,payout],[period]);
        Task<TaxiSettlementPreparationResult> Prepare(TaxiSettlementPreparationRequest r,TaxiSettlementContext c)=>
            new PrepareTaxiSettlement(new Source(new(TaxiSettlementContextState.Ready,c))).ExecuteAsync(r,default);
        var result=await Prepare(request,context);
        Check(result.State==TaxiSettlementPreparationState.PreviewReady && result.Drafts?.Count==3 &&
            result.Drafts.All(d=>d.PeriodRevision==period.PeriodRevision && d.FiscalYearId==period.FiscalYearId &&
                d.Lines.Sum(l=>l.Debit)==d.Lines.Sum(l=>l.Credit)),"complete internally verified facts produce balanced journal drafts");
        Check((await Prepare(request with {Collection=request.Collection with {DistinctEventVerified=null}},context)).State==
            TaxiSettlementPreparationState.NeedsEvidence,"missing overlap evidence cannot produce a journal draft");
        Check((await Prepare(request,context with {Identities=[collection,fee,payout with {EvidenceId=Guid.NewGuid()}]})).State==
            TaxiSettlementPreparationState.Conflict,"stored identity evidence must match");
        Check((await Prepare(request,context with {Periods=[period with {IsOpen=false}]})).State==
            TaxiSettlementPreparationState.OutsidePilot,"closed period blocks draft");
        Check((await Prepare(request,context with {PayoutEvidence=evidence with {Credit=credit with {LedgerAccount="1932"}}})).State==
            TaxiSettlementPreparationState.Conflict,"payout uses current mapped account");
        Check((await new PrepareTaxiSettlement(new Source(new(TaxiSettlementContextState.Missing))).ExecuteAsync(request,default)).State==
            TaxiSettlementPreparationState.NeedsEvidence,"missing persisted context is not ready");
        Check(result.PeriodBalances is {Count:1} && result.PeriodBalances[0].Closing==0m,
            "single month settlement clears");
        // Collection and fee in February, payout in April. March has no event.
        // These are independently verified synthetic dates, not month-end guesses.
        var april=date.AddMonths(2);
        var payoutPeriod=period with {Month=april.Month,PeriodRevision=Guid.NewGuid()};
        var laterRequest=request with {Payout=request.Payout with {OccurredOn=april}};
        var laterContext=context with {Periods=[period,payoutPeriod],PayoutEvidence=evidence with
            {Credit=credit with {BookingDate=april},Expectation=evidence.Expectation with {Earliest=april,Latest=april}}};
        var later=await Prepare(laterRequest,laterContext);
        Check(later.State==TaxiSettlementPreparationState.PreviewReady && later.Drafts?.Count==3 &&
            later.Drafts[2].AccountingDate==april && later.Drafts[2].PeriodRevision==payoutPeriod.PeriodRevision,
            "cross-month payout retains own date and revision");
        Check(later.PeriodBalances is {Count:3} && later.PeriodBalances[0]==new TaxiSettlementMonthBalance(date,0m,1060m,250m,810m) &&
            later.PeriodBalances[1]==new TaxiSettlementMonthBalance(date.AddMonths(1),810m,0m,0m,810m) &&
            later.PeriodBalances[2]==new TaxiSettlementMonthBalance(april,810m,0m,810m,0m),
            "unpaid clearing balance carries across empty month and clears on actual payout");
        Check((await Prepare(laterRequest,laterContext with {Periods=[period,payoutPeriod with {IsOpen=false}]})).State==
            TaxiSettlementPreparationState.OutsidePilot,"locked payout month prevents preview");
        Check((await Prepare(laterRequest,laterContext with {Periods=[period,payoutPeriod with {FiscalYearId=Guid.NewGuid()}]})).State==
            TaxiSettlementPreparationState.Conflict,"inconsistent fiscal year identity rejected");
        Check((await Prepare(laterRequest,laterContext with {Periods=[period]})).State==
            TaxiSettlementPreparationState.Conflict,"missing payout period rejected");
        // The preview extension must not broaden the existing journal writer.
        var platform=TaxiIncomeReportPolicy.FromPlatform(origin,new IncomeStatement("uber",date,
            date.AddMonths(1).AddDays(-1),"SEK",1060m,null,null,null,250m,60m,null,null,null,"fixture")).Report!;
        Check(!RegisterTaxiJournal.InPilot(laterRequest with {Report=platform}),"cross-month definitive posting remains disabled");
        Console.WriteLine("Taxi settlement preparation and period balance checks passed.");
    }
    private sealed class Source(TaxiSettlementContextResult result):ITaxiSettlementContextReader
    {
        public Task<TaxiSettlementContextResult> ReadAsync(TaxiSettlementPreparationRequest request,CancellationToken ct)
            =>Task.FromResult(result);
    }
}
