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
        foreach (var quote in new[] {"Biltvätt, premium","Däck 205/55"})
        {
            var clean=ExpenseDiscovery.CleanEvidence(quote);
            var withEvidence=observation with { Evidence=clean };
            Check(clean==quote && Decide(org,fresh,withEvidence,[1,0]).State=="new_category",
                "literal evidence with punctuation and digits");
            Check((first with { Observation=withEvidence }).Correct(org,Guid.NewGuid(),"owner","Kontroll",DateTimeOffset.UtcNow)!=null,
                "literal evidence remains correctable");
        }
        Check(ExpenseDiscovery.CleanEvidence("Däck\n205/55")=="Däck 205/55","normalize LF in evidence");
        Check(ExpenseDiscovery.CleanEvidence("Biltvätt,\r\npremium")=="Biltvätt, premium","normalize CRLF in evidence");
        Check(ExpenseDiscovery.CleanEvidence("Däck\r205/55")=="Däck 205/55","normalize CR in evidence");
        Check(ExpenseDiscovery.CleanEvidence("Däck\u0000205/55")==null,"reject other control characters in evidence");
        Check(ExpenseDiscovery.CleanEvidence(new string('a',179)+"\r\n")==null,"retain raw evidence length limit");
        Check(ExpenseDiscovery.CleanEvidence("\r\n")==null,"require actual evidence");
        Check(ExpenseDiscovery.SafeText("Däck\n205/55")==null,"unchanged description control-character filter");
        Check(ExpenseDiscovery.Label("Biltvätt\npremium")==null,"unchanged label control-character filter");
        Check(ExpenseDiscovery.SafeText("Dubbdäck 205/55")=="Dubbdäck","filter digit tokens");
        Check(ExpenseDiscovery.SafeText("Kontroll 850101-1234")=="Kontroll","filter identifier");
        Check(ExpenseDiscovery.SafeText("Biltvätt, premium.;:")=="Biltvätt premium","trim trailing punctuation");
        Check(ExpenseDiscovery.SafeText("Kontroll a@b.se https://example.invalid WWW.example.invalid")=="Kontroll","filter email and URL tokens");
        Check(ExpenseDiscovery.SafeText("123 205/55")==null,"digits only");
        Check(ExpenseDiscovery.SafeText("AB 123")==null,"fewer than three letters");
        Check(ExpenseDiscovery.SafeText("Kontroll #") == null,"remaining invalid characters");
        Check(ExpenseDiscovery.Label("Bensin 123456")==null,"reject identifiers");
    }
}
