namespace Taxora.Api.Accounting;

public sealed record InstallmentInvoice(Guid DocumentId,string Supplier,DateOnly IssueDate,decimal GrossAmount);
public sealed record InstallmentMatch(Guid DocumentId,IReadOnlyList<Guid> TransactionIds);

// Deliberately conservative: no subset search, no choice between competing
// invoices, no synthetic partial amount, and no inferred payment confirmation.
public static class BankInstallmentMatching
{
    public const int MaximumDaysAfterInvoice = 180;
    public const int MaximumGroupSize = 20;
    public static IReadOnlyList<InstallmentMatch> Find(IEnumerable<BankMatchPayment> rows,IEnumerable<InstallmentInvoice> invoices)
    {
        var bankRows=rows.ToArray();var docs=invoices.ToArray();
        if(bankRows.Select(r=>r.Id).Distinct().Count()!=bankRows.Length || docs.Select(d=>d.DocumentId).Distinct().Count()!=docs.Length) return [];
        var index=docs.Where(i=>i.GrossAmount>0).GroupBy(i=>MerchantIdentityPolicy.MatchingKey(i.Supplier))
            .ToDictionary(g=>g.Key,g=>g.ToArray());
        var groups=new Dictionary<Guid,List<BankMatchPayment>>();
        var totals=new Dictionary<Guid,decimal>();
        var ambiguous=new HashSet<Guid>();
        foreach(var row in bankRows)
        {
            var key=MerchantIdentityPolicy.MatchingKey(row.Description);
            if(row.Amount>=0 || key.Length==0 || !index.TryGetValue(key,out var possible)) continue;
            var found=possible.Where(i=>-row.Amount<=i.GrossAmount &&
                row.BookingDate.DayNumber-i.IssueDate.DayNumber is >=0 and <=MaximumDaysAfterInvoice).ToArray();
            if(found.Length>1)
            {
                foreach(var i in found) ambiguous.Add(i.DocumentId);
                continue;
            }
            if(found.Length!=1) continue;
            var match=found[0];
            if(!groups.TryGetValue(match.DocumentId,out var group)) groups[match.DocumentId]=group=new();
            group.Add(row);totals[match.DocumentId]=match.GrossAmount;
        }
        return groups.Where(g=>!ambiguous.Contains(g.Key) && g.Value.Count is >=2 and <=MaximumGroupSize &&
            g.Value.Sum(r=>-r.Amount)==totals[g.Key] &&
            g.Value.Select(r=>(r.BookingDate,r.Amount,MerchantIdentityPolicy.MatchingKey(r.Description))).Distinct().Count()==g.Value.Count)
            .Select(g=>new InstallmentMatch(g.Key,g.Value.OrderBy(r=>r.BookingDate).ThenBy(r=>r.Id).Select(r=>r.Id).ToArray()))
            .ToArray();
    }
}
