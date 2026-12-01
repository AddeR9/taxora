using System.Globalization;
using System.Text;
namespace Taxora.Api.Accounting;

// Evidence suggestions only. A matching amount does not establish payment, business purpose or VAT.
public sealed record BankMatchPayment(Guid Id,DateOnly BookingDate,string Description,decimal Amount);
public sealed record BankMatchDocument(Guid Id,DateOnly DocumentDate,string Supplier,decimal GrossAmount);
public sealed record BankMatchHint(string State,Guid? DocumentId=null);
public static class BankDocumentMatching
{
    public const int WindowDays=3;
    private static readonly (string Alias,string Key)[] Aliases={
        ("CIRCLE K","CIRCLE K"),("CIRCKEL K","CIRCLE K"),("CIRCLEK","CIRCLE K"),
        ("OKQ8","OKQ8"),("OK Q8","OKQ8"),("ST1","ST1"),("PREEM","PREEM"),
        ("INGO","INGO"),("TANKA","TANKA"),("GULF","GULF"),("DIN X","DIN X"),("DINX","DIN X"),
        ("SHELL","SHELL"),("GLIMRA","GLIMRA"),("WASH WORLD","WASH WORLD"),
        ("DACKIA","DACKIA"),("VIANOR","VIANOR"),("EUROMASTER","EUROMASTER"),("MEKONOMEN","MEKONOMEN"),
        ("EASYPARK","EASYPARK"),("AIMO PARK","AIMO PARK"),("COMVIQ","COMVIQ"),("TELIA","TELIA"),
        ("TELENOR","TELENOR"),("TELE2","TELE2"),("AKARNET","AKARNET"),("FOLKSAM","FOLKSAM"),
        ("TRYGG HANSA","TRYGG HANSA"),("IONITY","IONITY"),("TOYOTA FINANS","TOYOTA FINANS")
    };
    private static string Merchant(string value)
    {
        var b=new StringBuilder();
        foreach(var c in value.Normalize(NormalizationForm.FormD))
        {
            if(CharUnicodeInfo.GetUnicodeCategory(c)==UnicodeCategory.NonSpacingMark)continue;
            b.Append(char.IsLetterOrDigit(c)?char.ToUpperInvariant(c):' ');
        }
        var name=string.Join(" ",b.ToString().Split(' ',StringSplitOptions.RemoveEmptyEntries));
        foreach(var prefix in new[]{"KORTKOP ","KORTBETALNING ","KORTTRANSAKTION "})
            if(name.StartsWith(prefix,StringComparison.Ordinal)){name=name[prefix.Length..];break;}
        foreach(var (alias,key) in Aliases)
            if(name==alias||name.StartsWith(alias+" ",StringComparison.Ordinal))return key;
        // Generic payment texts are not supplier identities.
        if(name.Length<4||name is "SWISH" or "BANKGIRO" or "PLUSGIRO" or "AUTOGIRO" or "BETALNING" or "KORTKOP" or "OVERFORING" or "PAYPAL" or "KLARNA")return "";
        return name;
    }
    public static IReadOnlyDictionary<Guid,BankMatchHint> Find(IEnumerable<BankMatchPayment> payments,IEnumerable<BankMatchDocument> documents)
    {
        var lookup=new Dictionary<(decimal Amount,string Merchant,int Day),List<Guid>>();
        foreach(var doc in documents)
        {
            var merchant=Merchant(doc.Supplier);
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
            var merchant=Merchant(payment.Description);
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
