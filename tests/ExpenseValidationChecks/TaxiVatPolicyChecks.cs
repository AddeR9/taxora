using Taxora.Domain.Accounting;

internal static class TaxiVatPolicyChecks
{
    private static void Check(bool value,string label)
    { if (!value) throw new Exception("Failed: "+label); }

    public static void Run()
    {
        TaxiVatAssessment Assess(TaxiVatFacts facts)=>TaxiVatPolicy.Assess(facts);
        var operating=new TaxiVatFacts(TaxiVatCostKind.VehicleOperating,500m,100m,
            SourceVerified:true,DomesticTreatmentVerified:true,VatEntitlementVerified:true,
            BusinessUseVerified:true,VehicleAssetOrRentedForTaxableActivity:true);
        var full=Assess(operating);
        Check(full.State==TaxiVatState.Assessed && full.DeductibleVat==100m &&
            full.Issues.Count==0,"verified eligible vehicle operation uses actual VAT amount");
        Check(Assess(operating with {SourceVerified=null}).DeductibleVat==null,
            "AI extraction not sufficient tax evidence");
        Check(Assess(operating with {StatedVat=null}).Issues.Contains(TaxiVatIssue.SourceDocument),
            "missing VAT never calculated from gross");
        Check(Assess(operating with {DomesticTreatmentVerified=null}).State==TaxiVatState.NeedsEvidence,
            "SEK amount alone does not establish domestic treatment");
        Check(Assess(operating with {DomesticTreatmentVerified=false}).State==TaxiVatState.OutsidePilot,
            "foreign and reverse-charge treatment excluded");
        Check(Assess(operating with {VatEntitlementVerified=null}).Issues.Contains(TaxiVatIssue.VatEntitlement),
            "registration alone does not establish entitlement");
        Check(Assess(operating with {BusinessUseVerified=false}).DeductibleVat==null,
            "unestablished business use not guessed");
        Check(Assess(operating with {VehicleAssetOrRentedForTaxableActivity=null}).Issues.Contains(TaxiVatIssue.VehicleStatus),
            "vehicle status required for full operating-cost deduction in pilot");
        var office=operating with {Kind=TaxiVatCostKind.OrdinaryBusiness,VehicleAssetOrRentedForTaxableActivity=null};
        Check(Assess(office).DeductibleVat==100m,"eligible ordinary purchase does not require vehicle facts");
        foreach(var kind in new[]{TaxiVatCostKind.InsurancePremium,TaxiVatCostKind.VehicleTax})
        {
            var exempt=new TaxiVatFacts(kind,500m,0m,true,true);
            Check(Assess(exempt).State==TaxiVatState.Assessed && Assess(exempt).DeductibleVat==0m,
                "verified no-VAT charge yields zero");
            Check(Assess(exempt with {StatedVat=null}).DeductibleVat==null,
                "missing VAT not confused with known zero");
            Check(Assess(exempt with {StatedVat=100m}).State==TaxiVatState.Conflict,
                "unexpected VAT on pure insurance or tax charge reviewed");
        }
        Check(Assess(operating with {StatedVat=0m,SourceVerified=null}).DeductibleVat==null,
            "unverified zero not treated as definitive");
        var rental=operating with {Kind=TaxiVatCostKind.VehicleRental,TaxableTaxiRentalVerified=true};
        Check(Assess(rental).DeductibleVat==100m,"qualifying taxable taxi rental full VAT not fifty percent");
        Check(Assess(rental with {TaxableTaxiRentalVerified=null}).Issues.Contains(TaxiVatIssue.TaxiRentalUse),
            "leasing account does not establish qualifying rental");
        foreach(var special in new[]{TaxiVatCostKind.VehicleAcquisition,TaxiVatCostKind.ForeignOrReverseCharge})
            Check(Assess(operating with {Kind=special}).State==TaxiVatState.OutsidePilot,
                "asset purchase and cross-border rules remain separate");
        foreach(var invalid in new[]{-1m,500m,501m,99.999m})
            Check(Assess(operating with {StatedVat=invalid}).State==TaxiVatState.Conflict,
                "impossible or imprecise VAT rejected");
        Check(Assess(operating with {Gross=0m}).State==TaxiVatState.Conflict,"invalid gross rejected");
        Check(TaxiVatPolicy.FromAccountHint("5612")==TaxiVatCostKind.InsuranceOrTaxHint &&
            Assess(new(TaxiVatPolicy.FromAccountHint("5612"),500m,0m)).DeductibleVat==null,
            "mixed insurance/tax account does not establish nature or zero VAT");
        Check(Assess(new(TaxiVatPolicy.FromAccountHint("5611"),500m,100m)).DeductibleVat==null,
            "fuel account hint does not prove deduction");
        Console.WriteLine("Taxi VAT policy checks passed.");
    }
}
