using Taxora.Api.Accounting;

internal static class ExpenseDiscoveryChecks
{
    internal static void Run()
    {
        static void Check(bool value,string name)
        {
            if (!value) throw new Exception("Expense discovery: "+name);
        }
        var org=Guid.NewGuid();
        var other=Guid.NewGuid();
        var source=Guid.NewGuid();
        var fresh=Guid.NewGuid();
        var observation=new ExpenseObservation("Inspektion av utrustning","Kontroll","Inspection","new_category");
        var first=new ExpenseDiscovery(observation,"fixture","a",[1,0],new("new_category",[]),[]);
        Check(first.Current == null,"no self-training");
        var saved=first.Correct(org,Guid.NewGuid(),"owner","Teknisk kontroll",DateTimeOffset.UtcNow)!;
        var json=ExpenseMemory.Write("""{"category":"unknown","account":null,"payment":"unknown"}""",saved);
        var restored=ExpenseMemory.Read(json)!;
        Check(restored.Current?.Name=="Teknisk kontroll" && json.Contains("\"category\":\"unknown\""),"roundtrip without posting");
        var example=new ExpenseExample(org,source,restored.Current!,observation.Description!,"a",[1,0]);
        var next=observation with { Description="Kontroll av instrument", Evidence="Instrument check" };
        TypeDecision Decide(Guid tenant,Guid doc,ExpenseObservation o,float[] v,params ExpenseExample[] examples)
            => ExpenseDiscovery.Decide(tenant,doc,o,"a",v,examples);
        Check(Decide(org,fresh,next,[1,0]).State=="new_category","held-out category");
        Check(Decide(org,fresh,next,[.99f,.02f],example).State=="matched","one correction, simulated embeddings");
        Check(Decide(other,fresh,next,[1,0],example).Candidates.Length==0,"tenant boundary");
        Check(Decide(org,source,next,[1,0],example).Candidates.Length==0,"exclude self");
        Check(Decide(org,fresh,next,[0,1],example).State=="new_category","unrelated");
        Check(Decide(org,fresh,next with {Evidence=null},[1,0],example).State=="insufficient_evidence","missing evidence");
        Check(Decide(org,fresh,next,[1,0],example,example with {Type=example.Type with {Id=Guid.NewGuid()}}).State=="ambiguous","collision");
        Check(Decide(org,fresh,next,[1,0],example with {Space="b"}).State=="new_category","vector space mismatch");
        Check(ExpenseDiscovery.Decide(org,fresh,observation,null,null,[example]).State=="matched","exact fallback");
        Check(saved.Correct(org,Guid.NewGuid(),"owner",null,DateTimeOffset.UtcNow)?.Current==null,"withdraw");
        Check(ExpenseDiscovery.Label("Bensin 123456")==null,"reject identifiers");
    }
}
