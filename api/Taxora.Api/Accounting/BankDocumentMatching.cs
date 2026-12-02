namespace Taxora.Api.Accounting;

// Evidence suggestions only. A matching amount does not establish payment, business purpose or VAT.
public sealed record BankMatchPayment(Guid Id,DateOnly BookingDate,string Description,decimal Amount);
public sealed record BankMatchDocument(Guid Id,DateOnly DocumentDate,string Supplier,decimal GrossAmount,
    DateOnly? ProposedDueDate=null);
public sealed record BankMatchHint(string State,Guid? DocumentId=null,string? MatchBasis=null);
public sealed record BankMatchSearchWindow(DateOnly DocumentStart,DateOnly DocumentEnd,
    DateOnly PaymentStart,DateOnly PaymentEnd);
public static class BankDocumentMatching
{
    public const int WindowDays=3;
    // Explicit bounded proposal policy, not a legal payment term.
    public const int MaximumInvoiceDueLagDays=120;
    public const int MaximumKnownMerchantLateDays=60;
    private const int MaximumAnchorSpan=MaximumInvoiceDueLagDays+MaximumKnownMerchantLateDays;

    // Include all documents that could match a target payment, and all payments
    // that could compete for any of those documents (including adjacent months).
    // The endpoint fails closed if either complete bounded set exceeds its cap.
    public static BankMatchSearchWindow SearchWindow(DateOnly start,DateOnly end) =>
        new(start.AddDays(-MaximumAnchorSpan-WindowDays),end.AddDays(WindowDays),
            start.AddDays(-MaximumAnchorSpan-2*WindowDays),end.AddDays(MaximumAnchorSpan+2*WindowDays));

    public static IReadOnlyDictionary<Guid,BankMatchHint> Find(IEnumerable<BankMatchPayment> payments,IEnumerable<BankMatchDocument> documents)
    {
        var lookup=new Dictionary<(decimal Amount,string Merchant,int Day),List<(Guid Id,bool DueAnchor)>>();
        foreach(var doc in documents)
        {
            var merchant=MerchantIdentityPolicy.MatchingKey(doc.Supplier);
            if(doc.GrossAmount<=0||merchant.Length==0)continue;
            void Add(DateOnly date,bool dueAnchor)
            {
                var key=(doc.GrossAmount,merchant,date.DayNumber);
                if(!lookup.TryGetValue(key,out var list))lookup[key]=list=new();
                list.Add((doc.Id,dueAnchor));
            }
            Add(doc.DocumentDate,false);
            if(doc.ProposedDueDate is DateOnly due && due.DayNumber-doc.DocumentDate.DayNumber is >0 and <=MaximumInvoiceDueLagDays)
            {
                Add(due,true);
                // Only curated identities may use a bounded late-payment proposal.
                // All competing payments/documents still participate in ambiguity checks.
                if(MerchantIdentityPolicy.KnownIdentity(doc.Supplier) is not null)
                    for(var offset=WindowDays+1;offset<=MaximumKnownMerchantLateDays;offset++)
                        Add(due.AddDays(offset-WindowDays),true);
            }
        }
        var candidates=new Dictionary<Guid,(HashSet<Guid> Found,HashSet<Guid> IssueMatches)>();
        var references=new Dictionary<Guid,int>();
        foreach(var payment in payments)
        {
            if(payment.Amount>=0)continue;
            var merchant=MerchantIdentityPolicy.MatchingKey(payment.Description);
            if(merchant.Length==0)continue;
            var found=new HashSet<Guid>();
            var issueMatches=new HashSet<Guid>();
            for(var day=payment.BookingDate.DayNumber-WindowDays;day<=payment.BookingDate.DayNumber+WindowDays;day++)
                if(lookup.TryGetValue((-payment.Amount,merchant,day),out var list))
                    foreach(var (id,dueAnchor) in list)
                    {
                        found.Add(id);
                        if(!dueAnchor)issueMatches.Add(id);
                    }
            if(found.Count==0)continue;
            candidates.Add(payment.Id,(found,issueMatches));
            foreach(var id in found)references[id]=references.GetValueOrDefault(id)+1;
        }
        return candidates.ToDictionary(x=>x.Key,x=>
        {
            var (found,issueMatches)=x.Value;
            if(found.Count!=1 || references[found.First()]!=1)return new BankMatchHint("ambiguous");
            var id=found.First();
            return new BankMatchHint("suggested",id,issueMatches.Contains(id)?null:"due_date");
        });
    }
}
