namespace Taxora.Api.Accounting;

// All balances describe invoice evidence, never verified bank payments or a ledger balance.
public sealed record LoanNoticeEvidence(Guid DocumentId,DateOnly DocumentDate,decimal Principal,
    decimal Interest,decimal Fees,decimal Rounding,decimal? ReportedBalance,string? BalanceBasis);
public sealed record LoanNoticeComparison(Guid DocumentId,DateOnly DocumentDate,decimal Principal,
    decimal Interest,decimal Fees,decimal Rounding,decimal? ReportedBalance,string? BalanceBasis,
    decimal? ExpectedBefore,decimal? ExpectedAfter,string Comparison,decimal? Difference);
public sealed record LoanNoticeHistory(IReadOnlyList<LoanNoticeComparison> Notices);

public static class LoanBalanceRules
{
    private const decimal Maximum=9999999999999999m;
    private static bool Money(decimal value)=>value>=0m&&value<=Maximum&&decimal.Round(value,2)==value;
    private static int Month(DateOnly date)=>date.Year*12+date.Month;

    public static LoanNoticeHistory Build(IEnumerable<LoanNoticeEvidence> evidence)
    {
        // Repeated document IDs cannot add amortization or create a second observation.
        var unique=evidence.GroupBy(x=>x.DocumentId).Where(g=>g.Count()==1).Select(g=>g.Single())
            .OrderBy(x=>x.DocumentDate).ThenBy(x=>x.DocumentId).ToArray();
        var counts=unique.GroupBy(x=>Month(x.DocumentDate)).ToDictionary(g=>g.Key,g=>g.Count());
        var result=new List<LoanNoticeComparison>();
        foreach(var notice in unique)
        {
            decimal? before=null,after=null;
            if(notice.ReportedBalance is decimal balance&&Money(balance)&&Money(notice.Principal)&&notice.Principal>0)
            {
                if(notice.BalanceBasis=="after_payment"&&Money(balance+notice.Principal))
                {after=balance;before=balance+notice.Principal;}
                else if(notice.BalanceBasis=="before_payment"&&balance>=notice.Principal)
                {before=balance;after=balance-notice.Principal;}
            }
            var previous=result.LastOrDefault();
            var state="first";decimal? difference=null;
            if(counts[Month(notice.DocumentDate)]>1)state="multiple";
            else if(before is null||after is null)state="unknown";
            else if(previous!=null)
            {
                if(counts[Month(previous.DocumentDate)]>1)state="multiple";
                else if(Month(notice.DocumentDate)-Month(previous.DocumentDate)!=1)state="gap";
                else if(previous.ExpectedAfter is not decimal previousAfter)state="unknown";
                else
                {
                    difference=before.Value-previousAfter;
                    state=difference==0?"consistent":"difference";
                }
            }
            result.Add(new(notice.DocumentId,notice.DocumentDate,notice.Principal,notice.Interest,notice.Fees,
                notice.Rounding,notice.ReportedBalance,notice.BalanceBasis,before,after,state,difference));
        }
        // Display most recent first; comparison remains with the previous chronological notice.
        result.Reverse();
        return new(result.AsReadOnly());
    }
}
