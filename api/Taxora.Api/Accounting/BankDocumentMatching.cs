namespace Taxora.Api.Accounting;

// Evidence suggestions only. A matching amount does not establish payment, business purpose or VAT.
public sealed record BankMatchPayment(Guid Id,DateOnly BookingDate,string Description,decimal Amount);
public sealed record BankMatchDocument(Guid Id,DateOnly DocumentDate,string Supplier,decimal GrossAmount);
public sealed record BankMatchHint(string State,Guid? DocumentId=null);
public static class BankDocumentMatching
{
    public const int WindowDays=3;
    public static IReadOnlyDictionary<Guid,BankMatchHint> Find(IEnumerable<BankMatchPayment> payments,IEnumerable<BankMatchDocument> documents)
    {
        var lookup=new Dictionary<(decimal Amount,string Merchant,int Day),List<Guid>>();
        foreach(var doc in documents)
        {
            var merchant=MerchantIdentityPolicy.MatchingKey(doc.Supplier);
            if(doc.GrossAmount<=0||merchant.Length==0)continue;
            var key=(doc.GrossAmount,merchant,doc.DocumentDate.DayNumber);
            if(!lookup.TryGetValue(key,out var list))lookup[key]=list=new();
            list.Add(doc.Id);
        }
        var candidates=new Dictionary<Guid,HashSet<Guid>>();
        var references=new Dictionary<Guid,int>();
        foreach(var payment in payments)
        {
            if(payment.Amount>=0)continue;
            var merchant=MerchantIdentityPolicy.MatchingKey(payment.Description);
            if(merchant.Length==0)continue;
            var found=new HashSet<Guid>();
            for(var day=payment.BookingDate.DayNumber-WindowDays;day<=payment.BookingDate.DayNumber+WindowDays;day++)
                if(lookup.TryGetValue((-payment.Amount,merchant,day),out var list))found.UnionWith(list);
            if(found.Count==0)continue;
            candidates.Add(payment.Id,found);
            foreach(var id in found)references[id]=references.GetValueOrDefault(id)+1;
        }
        return candidates.ToDictionary(x=>x.Key,x=>x.Value.Count==1&&references[x.Value.First()]==1
            ?new BankMatchHint("suggested",x.Value.First()):new BankMatchHint("ambiguous"));
    }
}
