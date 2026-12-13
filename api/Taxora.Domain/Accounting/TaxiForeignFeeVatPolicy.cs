using Taxora.Api.Accounting;

namespace Taxora.Domain.Accounting;

public enum TaxiForeignSupplierTerritory { Unknown, OtherEuVatTerritory, OutsideEuVatTerritory }
public enum TaxiForeignFeeVatIssue { InvalidScope, InvalidAmounts, SupplierTerritory, InvoiceEvidence,
    BuyerAndSupplierStatus, ReverseChargeTreatment, DeductionEntitlement, TaxRecognitionDate,
    CurrencyEvidence, PriorRecognition, FiscalPeriod, YearEndTreatment }
public sealed record TaxiForeignFeeVatFacts(TaxiIncomeReportOrigin Origin, Guid EvidenceId,
    TaxiForeignSupplierTerritory SupplierTerritory, decimal TaxableBaseSek, decimal? SupplierChargedVat,
    DateOnly? TaxRecognitionDate, bool? InvoiceVerified=null, bool? BuyerAndSupplierStatusVerified=null,
    bool? SwedishReverseCharge25Verified=null, bool? FullDeductionVerified=null,
    bool? TaxRecognitionDateVerified=null, bool? AmountsInSekVerified=null,
    bool? NoPriorVatRecognition=null);
public sealed record TaxiForeignFeeVatAmounts(int PurchaseBaseField, decimal PurchaseBase,
    int OutputVatField, decimal OutputVat, int DeductionField, decimal DeductibleVat);
public sealed record TaxiForeignFeeVatAssessment(TaxiVatState State, IReadOnlyList<TaxiForeignFeeVatIssue> Issues,
    Guid? EvidenceId=null, DateOnly? TaxRecognitionDate=null, Guid? FiscalYearId=null, Guid? PeriodRevision=null,
    TaxiForeignFeeVatAmounts? Amounts=null);

// A VAT assessment, NOT a posting or tax return. The verified invoice and
// applicable tax recognition date must be established separately from the
// platform payment/offset date, including international timing rules.
// References: Skatteverket, Köpa tjänster från andra EU-länder / länder
// utanför EU; När ska jag deklarera moms; Fylla i momsdeklarationen.
// Scope: one verified SEK service, Swedish 25% reverse charge, full deduction,
// zero VAT charged by supplier, within the report's fiscal year. No FX,
// partial deduction, foreign VAT, mixed services or year-end adjustments.
public static class TaxiForeignFeeVatPolicy
{
    public const string RuleVersion="taxi-foreign-fee-vat-v1";
    public static TaxiForeignFeeVatAssessment Assess(TaxiIncomeReport report,TaxiForeignFeeVatFacts? facts,
        TaxiIncomePeriodEvidence? period)
    {
        ArgumentNullException.ThrowIfNull(report);
        if(facts is null) return Fail(TaxiVatState.NeedsEvidence,TaxiForeignFeeVatIssue.InvoiceEvidence);
        if(facts.Origin!=report.Origin || facts.EvidenceId==Guid.Empty ||
            report.Provider is not (TaxiIncomeProvider.Uber or TaxiIncomeProvider.Bolt) ||
            !Enum.IsDefined(facts.SupplierTerritory))
            return Fail(TaxiVatState.Conflict,TaxiForeignFeeVatIssue.InvalidScope);
        if(!ExpensePostingPolicy.IsValidMoney(facts.TaxableBaseSek) || facts.TaxableBaseSek<=0m ||
            (facts.SupplierChargedVat is decimal supplied && !ExpensePostingPolicy.IsValidMoney(supplied)))
            return Fail(TaxiVatState.Conflict,TaxiForeignFeeVatIssue.InvalidAmounts);
        if(facts.SupplierChargedVat>0m || facts.SwedishReverseCharge25Verified==false)
            return Fail(TaxiVatState.OutsidePilot,TaxiForeignFeeVatIssue.ReverseChargeTreatment);
        if(facts.FullDeductionVerified==false)
            return Fail(TaxiVatState.OutsidePilot,TaxiForeignFeeVatIssue.DeductionEntitlement);
        if(facts.NoPriorVatRecognition==false)
            return Fail(TaxiVatState.Conflict,TaxiForeignFeeVatIssue.PriorRecognition);
        if(facts.AmountsInSekVerified==false)
            return Fail(TaxiVatState.OutsidePilot,TaxiForeignFeeVatIssue.CurrencyEvidence);
        var issues=new List<TaxiForeignFeeVatIssue>();
        if(facts.SupplierTerritory==TaxiForeignSupplierTerritory.Unknown) issues.Add(TaxiForeignFeeVatIssue.SupplierTerritory);
        if(facts.InvoiceVerified!=true || facts.SupplierChargedVat is null) issues.Add(TaxiForeignFeeVatIssue.InvoiceEvidence);
        if(facts.BuyerAndSupplierStatusVerified!=true) issues.Add(TaxiForeignFeeVatIssue.BuyerAndSupplierStatus);
        if(facts.SwedishReverseCharge25Verified!=true) issues.Add(TaxiForeignFeeVatIssue.ReverseChargeTreatment);
        if(facts.FullDeductionVerified!=true) issues.Add(TaxiForeignFeeVatIssue.DeductionEntitlement);
        if(facts.TaxRecognitionDateVerified!=true || facts.TaxRecognitionDate is null || facts.TaxRecognitionDate==default(DateOnly))
            issues.Add(TaxiForeignFeeVatIssue.TaxRecognitionDate);
        if(facts.AmountsInSekVerified!=true) issues.Add(TaxiForeignFeeVatIssue.CurrencyEvidence);
        if(facts.NoPriorVatRecognition!=true) issues.Add(TaxiForeignFeeVatIssue.PriorRecognition);
        if(period is null) issues.Add(TaxiForeignFeeVatIssue.FiscalPeriod);
        if(issues.Count>0) return new(TaxiVatState.NeedsEvidence,issues.AsReadOnly());
        var date=facts.TaxRecognitionDate!.Value;
        if(period!.OrganizationId!=report.Origin.OrganizationId || period.FiscalYearId==Guid.Empty ||
            period.PeriodRevision==Guid.Empty || period.Year!=date.Year || period.Month!=date.Month)
            return Fail(TaxiVatState.Conflict,TaxiForeignFeeVatIssue.FiscalPeriod);
        if(!period.IsOpen) return Fail(TaxiVatState.OutsidePilot,TaxiForeignFeeVatIssue.FiscalPeriod);
        if(date.Year!=report.Month.Year) return Fail(TaxiVatState.OutsidePilot,TaxiForeignFeeVatIssue.YearEndTreatment);
        var tax=decimal.Round(facts.TaxableBaseSek*0.25m,2,MidpointRounding.AwayFromZero);
        return new(TaxiVatState.Assessed,Array.Empty<TaxiForeignFeeVatIssue>(),facts.EvidenceId,date,
            period.FiscalYearId,period.PeriodRevision,
            new(facts.SupplierTerritory==TaxiForeignSupplierTerritory.OtherEuVatTerritory?21:22,
                facts.TaxableBaseSek,30,tax,48,tax));
    }
    private static TaxiForeignFeeVatAssessment Fail(TaxiVatState state,TaxiForeignFeeVatIssue issue)=>
        new(state,Array.AsReadOnly(new[]{issue}));
}
