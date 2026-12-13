namespace Taxora.Domain.Accounting;

// Movement of ONE verified settlement's clearing account, not the general
// ledger balance. Empty intermediate months carry the preceding balance.
public sealed record TaxiSettlementMonthBalance(DateOnly Month,decimal Opening,decimal Debit,decimal Credit,decimal Closing);
public static class TaxiSettlementPeriodProjection
{
    public static IReadOnlyList<TaxiSettlementMonthBalance>? Project(TaxiSettlementPlan plan,string? clearingAccount)
    {
        if(plan.State!=TaxiIncomePreviewState.PreviewReady || plan.Events is not {Count:>=2 and <=3} ||
            clearingAccount is not {Length:4} || !clearingAccount.StartsWith("15",StringComparison.Ordinal) ||
            clearingAccount.Any(c=>c is <'0' or >'9')) return null;
        var events=plan.Events;
        if(events.Any(e=>e.State!=TaxiIncomePreviewState.PreviewReady || e.AccountingDate is null ||
            e.AccountingDate==default(DateOnly) || e.EventId is null || e.EventId==Guid.Empty ||
            e.PeriodRevision is null || e.PeriodRevision==Guid.Empty || e.Lines is not {Count:>=2} ||
            e.Lines.Sum(l=>l.Debit)!=e.Lines.Sum(l=>l.Credit) ||
            !e.Lines.Any(l=>l.Account==clearingAccount)) ||
            events.Select(e=>e.EventId).Distinct().Count()!=events.Count)
            return null;
        var ordered=events.OrderBy(e=>e.AccountingDate).ToArray();
        var first=ordered[0].AccountingDate!.Value;
        var last=ordered[^1].AccountingDate!.Value;
        if(first.Year!=last.Year) return null; // year-end workflow is distinct
        var balances=new List<TaxiSettlementMonthBalance>();
        decimal running=0m;
        for(var month=first.Month;month<=last.Month;month++)
        {
            var lines=ordered.Where(e=>e.AccountingDate!.Value.Month==month).SelectMany(e=>e.Lines!)
                .Where(l=>l.Account==clearingAccount).ToArray();
            var debit=lines.Sum(l=>l.Debit);var credit=lines.Sum(l=>l.Credit);
            var closing=running+debit-credit;
            if(closing<0m) return null;
            balances.Add(new(new(first.Year,month,1),running,debit,credit,closing));
            running=closing;
        }
        return running==0m ? balances.AsReadOnly() : null;
    }
}
