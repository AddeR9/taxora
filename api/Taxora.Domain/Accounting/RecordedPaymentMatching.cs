namespace Taxora.Api.Accounting;

public sealed record RecordedPaymentCandidate(Guid PaymentId, Guid DocumentId, string Supplier, DateOnly PaymentDate, decimal Amount);
public sealed record RecordedPaymentMatch(Guid PaymentId, Guid DocumentId, DateOnly PaymentDate);

// Proposals only. Never resolve competing rows by choosing the nearest date.
public static class RecordedPaymentMatching
{
    public const int ReviewWindowDays = 30;

    public static IReadOnlyDictionary<Guid, RecordedPaymentMatch?> Find(
        IEnumerable<BankMatchPayment> bankRows, IEnumerable<RecordedPaymentCandidate> recorded)
    {
        var index = recorded.Where(p=>p.Amount>0)
            .GroupBy(p=>(p.Amount,MerchantIdentityPolicy.MatchingKey(p.Supplier)))
            .ToDictionary(g=>g.Key,g=>g.ToArray());
        var candidates = new Dictionary<Guid,RecordedPaymentCandidate[]>();
        var references = new Dictionary<Guid,int>();
        foreach(var bank in bankRows)
        {
            var key = MerchantIdentityPolicy.MatchingKey(bank.Description);
            if(bank.Amount>=0 || key.Length==0 || !index.TryGetValue((-bank.Amount,key),out var possible)) continue;
            var found = possible.Where(p=>Math.Abs(p.PaymentDate.DayNumber-bank.BookingDate.DayNumber)<=ReviewWindowDays).ToArray();
            if(found.Length==0) continue;
            candidates.Add(bank.Id,found);
            foreach(var item in found) references[item.PaymentId]=references.GetValueOrDefault(item.PaymentId)+1;
        }
        return candidates.ToDictionary(x=>x.Key,x=>x.Value.Length==1 && references[x.Value[0].PaymentId]==1
            ? new RecordedPaymentMatch(x.Value[0].PaymentId,x.Value[0].DocumentId,x.Value[0].PaymentDate) : null);
    }
}
