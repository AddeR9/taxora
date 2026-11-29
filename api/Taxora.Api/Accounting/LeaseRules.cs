namespace Taxora.Api.Accounting;

public sealed record LeaseBreakdown(decimal PeriodicAmount,decimal Fees,decimal Rounding,decimal Total);
public sealed record LeaseConfirmation(Guid UserId,DateTimeOffset ConfirmedAt);
public static class LeaseRules
{
    public static bool IsLeaseLine(string? nature)=>nature is "lease_periodic" or "lease_initial" or "lease_deposit" or "lease_buyout" or "lease_other";
    public static bool IsLease(string? category,InvoiceLineAssessment? assessment)=>
        category=="vehicle_lease"||assessment?.Lines.Any(l=>IsLeaseLine(l.Nature))==true;

    // Only a reconciled recurring rental invoice, not a financial lease classification,
    // a deposit, a buyout, an asset purchase or an initial/prepaid rental fee.
    public static LeaseBreakdown? Breakdown(InvoiceLineAssessment? assessment,decimal gross)
    {
        if(assessment is not {Reconciled:true}||gross<=0m||
            InvoiceLineValidation.Assess(assessment.Lines.ToArray(),gross) is not {Reconciled:true} valid||
            !valid.Lines.Any(l=>l.Nature=="lease_periodic"&&l.Amount>0m)||
            valid.Lines.Any(l=>l.Nature is not ("lease_periodic" or "fee" or "rounding")||
                (l.Nature=="rounding"?Math.Abs(l.Amount!.Value)>1m:l.Amount<=0m)))return null;
        decimal Sum(string nature)=>valid.Lines.Where(l=>l.Nature==nature).Sum(l=>l.Amount!.Value);
        var split=new LeaseBreakdown(Sum("lease_periodic"),Sum("fee"),Sum("rounding"),gross);
        return split.PeriodicAmount+split.Fees+split.Rounding==gross?split:null;
    }
}
