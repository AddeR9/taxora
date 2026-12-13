namespace Taxora.Domain.Accounting;

// Conservative consistency gate for the one-settlement/one-month pilot.
// Equal totals NEVER establish coverage, payment or tax treatment. The
// independently verified event facts must already establish those things.
// If a provider's reported basis is different, do not infer a conversion.
public static class TaxiIncomeReportCoveragePolicy
{
    public static bool Consistent(TaxiIncomeReport report,TaxiIncomeEventFacts collection,TaxiIncomeEventFacts? fee)
    {
        if(report is null || collection is null) return false;
        var a=report.Amounts;
        return collection.Origin==report.Origin && (fee is null || fee.Origin==report.Origin) &&
            a.GrossFare==collection.Amount && a.ReportedFareVat==collection.Vat &&
            (a.ReportedFareTotal is null || a.ReportedFareTotal==collection.Amount) &&
            a.PlatformFee==(fee?.Amount??0m) &&
            (a.ReportedPlatformVat is null || a.ReportedPlatformVat==(fee?.Vat??0m)) &&
            (a.Tips??0m)==0m && (a.Incentives??0m)==0m && (a.OtherIncome??0m)==0m &&
            (a.BomGross??0m)==0m;
    }
}
