using Taxora.Api.Accounting;
using Taxora.Domain.Accounting;

internal static class TaxiForeignFeeVatChecks
{
    private static void Check(bool ok,string label)
    { if(!ok) throw new Exception("Failed: "+label); }
    public static void Run()
    {
        var org=Guid.NewGuid();var origin=new TaxiIncomeReportOrigin(org,Guid.NewGuid(),Guid.NewGuid());
        var month=new DateOnly(2025,2,1);var taxDate=new DateOnly(2025,3,3);
        var report=TaxiIncomeReportPolicy.FromPlatform(origin,new IncomeStatement("uber",month,
            month.AddMonths(1).AddDays(-1),"SEK",1060m,null,null,null,200m,60m,0m,null,null,"fixture")).Report!;
        var period=new TaxiIncomePeriodEvidence(org,Guid.NewGuid(),Guid.NewGuid(),taxDate.Year,taxDate.Month,true);
        var facts=new TaxiForeignFeeVatFacts(origin,Guid.NewGuid(),TaxiForeignSupplierTerritory.OtherEuVatTerritory,
            200m,0m,taxDate,true,true,true,true,true,true,true);
        TaxiForeignFeeVatAssessment Assess(TaxiForeignFeeVatFacts? f,TaxiIncomePeriodEvidence? p)=>
            TaxiForeignFeeVatPolicy.Assess(report,f,p);
        var eu=Assess(facts,period);
        Check(eu.State==TaxiVatState.Assessed && eu.Amounts==new TaxiForeignFeeVatAmounts(21,200m,30,50m,48,50m) &&
            eu.TaxRecognitionDate==taxDate && eu.PeriodRevision==period.PeriodRevision && eu.EvidenceId==facts.EvidenceId,
            "EU main rule 25 percent and full deduction on independently established tax date");
        Check(Assess(facts with {SupplierTerritory=TaxiForeignSupplierTerritory.OutsideEuVatTerritory},period).Amounts==
            new TaxiForeignFeeVatAmounts(22,200m,30,50m,48,50m),"non-EU territory uses field 22");
        Check(Assess(facts with {TaxableBaseSek=199.98m},period).Amounts?.OutputVat==50m,"explicit SEK rounding");
        Check(Assess(null,period).State==TaxiVatState.NeedsEvidence,"monthly PDF cannot establish reverse charge");
        foreach(var missing in new[]{
            facts with {InvoiceVerified=null},facts with {SupplierChargedVat=null},
            facts with {SupplierTerritory=TaxiForeignSupplierTerritory.Unknown},
            facts with {BuyerAndSupplierStatusVerified=null},facts with {SwedishReverseCharge25Verified=null},
            facts with {FullDeductionVerified=null},facts with {TaxRecognitionDate=null},
            facts with {TaxRecognitionDateVerified=null},facts with {AmountsInSekVerified=null},
            facts with {NoPriorVatRecognition=null}})
            Check(Assess(missing,period) is {State:TaxiVatState.NeedsEvidence,Amounts:null},"missing verified fact blocks tax amount");
        Check(Assess(facts with {SupplierChargedVat=10m},period).State==TaxiVatState.OutsidePilot,"foreign charged VAT requires review");
        Check(Assess(facts with {FullDeductionVerified=false},period).State==TaxiVatState.OutsidePilot,"no automatic full deduction");
        Check(Assess(facts with {NoPriorVatRecognition=false},period).State==TaxiVatState.Conflict,"already reported VAT blocks");
        Check(Assess(facts,period with {Month=month.Month}).State==TaxiVatState.Conflict,"report month not substituted for tax date");
        Check(Assess(facts,period with {OrganizationId=Guid.NewGuid()}).State==TaxiVatState.Conflict,"foreign tenant period blocked");
        Check(Assess(facts,period with {IsOpen=false}).State==TaxiVatState.OutsidePilot,"locked tax month blocked");
        Check(Assess(facts with {TaxRecognitionDate=taxDate.AddYears(1)},period with {Year=period.Year+1}).State==
            TaxiVatState.OutsidePilot,"cross-year VAT requires separate treatment");
        Console.WriteLine("Taxi foreign fee VAT assessment checks passed.");
    }
}
