using Taxora.Application.Accounting;
using Taxora.Domain.Accounting;

internal static class TaxiIncomeAccountingChecks
{
    private static void Check(bool ok,string label)
    { if(!ok) throw new Exception("Failed: "+label); }

    public static async Task RunAsync()
    {
        var org=Guid.NewGuid();
        var origin=new TaxiIncomeReportOrigin(org,Guid.NewGuid(),Guid.NewGuid());
        var month=new DateOnly(2024,12,1);
        var report=TaxiIncomeReportPolicy.FromAkarnet(origin,month,1060m,1000m,60m,0m).Report!;
        var date=new DateOnly(2025,1,2);
        var period=new TaxiIncomePeriodEvidence(org,Guid.NewGuid(),Guid.NewGuid(),2025,1,true);
        var facts=new TaxiIncomeEventFacts(origin,Guid.NewGuid(),Guid.NewGuid(),
            TaxiIncomeEventKind.IntermediaryCollection,date,1060m,60m,"3043","1580",
            true,true,true,true,true,YearEndTreatmentVerified:true);
        var preview=TaxiIncomeSettlementPolicy.Preview(report,facts,period);
        Check(preview.State==TaxiIncomePreviewState.PreviewReady && preview.AccountingDate==date &&
            preview.PeriodRevision==period.PeriodRevision && preview.Lines!.Sum(l=>l.Debit)==1060m &&
            preview.Lines.Sum(l=>l.Credit)==1060m &&
            preview.Lines.Any(l=>l.Account=="2631"&&l.Credit==60m),"verified collection uses event date and gross");
        Check(TaxiIncomeSettlementPolicy.Preview(report,null,period).State==TaxiIncomePreviewState.NeedsEvidence,
            "monthly report never supplies payment");
        Check(TaxiIncomeSettlementPolicy.Preview(report,facts with {DistinctEventVerified=null},period).Lines==null,
            "overlap must be resolved");
        Check(TaxiIncomeSettlementPolicy.Preview(report,facts with {NoPriorRecognition=false},period).Lines==null,
            "prior recognition blocks preview");
        Check(TaxiIncomeSettlementPolicy.Preview(report,facts with {Origin=origin with {SourceRevision=Guid.NewGuid()}},period)
            .State==TaxiIncomePreviewState.Conflict,"stale revision rejected");
        Check(TaxiIncomeSettlementPolicy.Preview(report,facts,period with {IsOpen=false}).Lines==null,
            "locked period rejected");
        Check(TaxiIncomeSettlementPolicy.Preview(report,facts,period with {Year=2024}).Lines==null,
            "report month not substituted for event date");
        Check(TaxiIncomeSettlementPolicy.Preview(report,facts with {YearEndTreatmentVerified=null},period).Lines==null,
            "cross-year event requires separate year-end evidence");
        Check(TaxiIncomeSettlementPolicy.Preview(report,facts with {Vat=0m},period).Lines==null,
            "unexpected VAT not adjusted");
        var fee=TaxiIncomeSettlementPolicy.Preview(report,facts with {EventId=Guid.NewGuid(),
            Kind=TaxiIncomeEventKind.DomesticFeeOffset,Amount=250m,Vat=50m,Account="6050"},period);
        Check(fee.State==TaxiIncomePreviewState.PreviewReady && fee.Lines!.Any(l=>l.Account=="2641"&&l.Debit==50m)
            && fee.Lines.Any(l=>l.Account=="1580"&&l.Credit==250m),"verified domestic fee offset separate");
        var payout=TaxiIncomeSettlementPolicy.Preview(report,facts with {EventId=Guid.NewGuid(),
            Kind=TaxiIncomeEventKind.Payout,Amount=810m,Vat=0m,Account="1930"},period);
        Check(payout.State==TaxiIncomePreviewState.PreviewReady && payout.Lines!.Count==2 &&
            payout.Lines.All(l=>l.Account is "1930" or "1580"),"payout is transfer, no repeated income");

        var expectation=new TaxiPayoutExpectation(origin,Guid.NewGuid(),810m,date,date.AddDays(4),"verified-ref",true);
        var credit=new TaxiBankCredit(org,Guid.NewGuid(),Guid.NewGuid(),810m,date,"verified-ref",true,true,"1930");
        Check(TaxiPayoutMatching.Find(report,expectation,[credit]).TransactionId==credit.TransactionId,
            "unique independently verified payout can be suggested");
        Check(TaxiPayoutMatching.Find(report,null,[credit]).State==TaxiPayoutMatchState.NeedsEvidence,
            "no inferred net payout");
        Check(TaxiPayoutMatching.Find(report,expectation,[credit,credit with {TransactionId=Guid.NewGuid()}])
            .State==TaxiPayoutMatchState.Ambiguous,"competing bank rows block");
        Check(TaxiPayoutMatching.Find(report,expectation,[credit with {OrganizationId=Guid.NewGuid()}])
            .State==TaxiPayoutMatchState.NoMatch,"foreign bank row not matched");
        Check(TaxiPayoutMatching.Find(report,expectation,[credit with {Available=false}])
            .State==TaxiPayoutMatchState.Conflict,"consumed credit not reused");

        var competing=expectation with {SettlementId=Guid.NewGuid()};
        var batch=TaxiPayoutBatchMatching.Find([new(report,expectation),new(report,competing)],[credit]);
        Check(batch.All(m=>m.Match.State==TaxiPayoutMatchState.Ambiguous),
            "same bank credit cannot be suggested across two settlements");
        var extra=credit with {TransactionId=Guid.NewGuid(),BookingDate=date.AddDays(1)};
        var ambiguous=TaxiPayoutBatchMatching.Find([new(report,expectation),
            new(report,competing with {Latest=date})],[credit,extra]);
        Check(ambiguous.All(m=>m.Match.State==TaxiPayoutMatchState.Ambiguous),
            "ambiguous wider expectation still competes for credit");
        var unique=TaxiPayoutBatchMatching.Find([new(report,expectation)],[credit]);
        var collectionInput=new TaxiSettlementEventInput(facts,period);
        var feeInput=new TaxiSettlementEventInput(facts with {EventId=Guid.NewGuid(),
            Kind=TaxiIncomeEventKind.DomesticFeeOffset,Amount=250m,Vat=50m,Account="6050"},period);
        var payoutInput=new TaxiSettlementEventInput(facts with {EventId=Guid.NewGuid(),
            Kind=TaxiIncomeEventKind.Payout,Amount=810m,Vat=0m,Account="1930"},period);
        var plan=TaxiSettlementPlanPolicy.Preview(report,expectation,credit,unique,collectionInput,feeInput,payoutInput);
        Check(plan.State==TaxiIncomePreviewState.PreviewReady && plan.Events?.Count==3,
            "verified gross, fee and payout reconcile as separate events");
        Check(TaxiSettlementPlanPolicy.Preview(report,expectation,credit,batch,collectionInput,feeInput,payoutInput)
            .State==TaxiIncomePreviewState.Conflict,"competing payout blocks complete plan");
        Check(TaxiSettlementPlanPolicy.Preview(report,expectation,credit,unique,collectionInput,null,payoutInput)
            .State==TaxiIncomePreviewState.Conflict,"unexplained clearing residual rejected");
        Check(TaxiSettlementPlanPolicy.Preview(report,expectation,credit,unique,collectionInput,feeInput,
            payoutInput with {Facts=payoutInput.Facts with {EventId=facts.EventId}})
            .State==TaxiIncomePreviewState.Conflict,"reused event identity rejected");

        var secondaryCredit=credit with {LedgerAccount="1931"};
        var secondaryPlan=TaxiSettlementPlanPolicy.Preview(report,expectation,secondaryCredit,unique,
            collectionInput,feeInput,payoutInput with {Facts=payoutInput.Facts with {Account="1931"}});
        Check(secondaryPlan.State==TaxiIncomePreviewState.PreviewReady &&
            secondaryPlan.Events![2].Lines!.Any(l=>l.Account=="1931"&&l.Debit==810m),
            "payout uses mapped secondary bank ledger account");
        Check(TaxiSettlementPlanPolicy.Preview(report,expectation,secondaryCredit,unique,
            collectionInput,feeInput,payoutInput).State==TaxiIncomePreviewState.Conflict,
            "wrong mapped ledger account blocks preview");

        var first=new TaxiIncomeSource(origin.ReportId,TaxiIncomeProvider.Akarnet,report);
        var second=new TaxiIncomeSource(Guid.NewGuid(),TaxiIncomeProvider.Uber,null);
        var single=GetTaxiIncomeOverview.Project([first]);
        Check(!single.PossibleOverlap&&single.Items[0].State=="payment_pending","single report is still unrecognized");
        var platform=TaxiIncomeReportPolicy.FromPlatform(origin,new Taxora.Api.Accounting.IncomeStatement("uber",
            month,month.AddMonths(1).AddDays(-1),"SEK",1060m,null,null,null,250m,60m,null,null,null,"fixture")).Report!;
        Check(GetTaxiIncomeOverview.Project([new(origin.ReportId,TaxiIncomeProvider.Uber,platform)]).Items[0].State==
            "provider_evidence_missing","platform report alone never authorizes payment or booking");
        var overlap=GetTaxiIncomeOverview.Project([first,second]);
        Check(overlap.PossibleOverlap&&overlap.Items[0].State=="overlap_review"&&
            overlap.Items[1].State=="source_review","unknown competing source blocks aggregation");
        Check(GetTaxiIncomeOverview.Project([first,first]).PossibleOverlap,"duplicate input flagged");
        Check(GetTaxiIncomeOverview.Project([first with {History=TaxiIncomeHistory.ReversalExists},second])
            .Items[0].State=="reversal_history","immutable history takes precedence");
        var useCase=new GetTaxiIncomeOverview(new Source(new(TaxiIncomeOverviewError.None,[first])));
        Check((await useCase.ExecuteAsync(new(org,Guid.NewGuid(),month),default)).Overview?.Items.Count==1,
            "application projection from source");
        Check((await useCase.ExecuteAsync(new(Guid.NewGuid(),Guid.NewGuid(),month),default)).Error==
            TaxiIncomeOverviewError.InvalidRequest,"cross-tenant source rejected at application boundary");
        await TaxiPayoutBankChecks.RunAsync();
        await PrepareTaxiSettlementChecks.RunAsync();
        TaxiForeignFeeVatChecks.Run();
        Console.WriteLine("Taxi income accounting checks passed.");
    }

    private sealed class Source(TaxiIncomeSourcesResult result):ITaxiIncomeOverviewSource
    {
        public Task<TaxiIncomeSourcesResult> ReadAsync(TaxiIncomeOverviewRequest request,CancellationToken ct)
            => Task.FromResult(result);
    }
}
