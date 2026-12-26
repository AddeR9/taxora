using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Taxora.Api.Accounting;
using Taxora.Api.Data;

internal static class ExpenseMemoryDatabaseChecks
{
    // Stub only the external embedding service. Exercise the HTTP contract, EF, real[] and cosine path.
    private sealed class Embeddings : HttpMessageHandler, IHttpClientFactory
    {
        public int Requests;
        public string? Model;
        public string? Input;
        public HttpClient CreateClient(string name) => new(this,disposeHandler:false);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            using var body=System.Text.Json.JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            Requests++;
            Model=body.RootElement.GetProperty("model").GetString();
            var text=Input=body.RootElement.GetProperty("input").GetString();
            if (request.RequestUri?.AbsolutePath!="/v1/embeddings" ||
                Model is not ("text-embedding-3-small" or "text-embedding-3-large") ||
                body.RootElement.GetProperty("dimensions").GetInt32()!=256 ||
                body.RootElement.EnumerateObject().Count()!=3) throw new Exception("unexpected embedding payload");
            var vector=new float[256];
            vector[text=="Däckbyte" ? 1 : 0]=1;
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK) {
                Content=System.Net.Http.Json.JsonContent.Create(new { data=new[]{new {embedding=vector}} })
            };
        }
    }

    internal static async Task Run()
    {
        if (Environment.GetEnvironmentVariable("TAXORA_DISCOVERY_CI") != "1") return;
        // Fixed loopback endpoint for the disposable CI service, never an app connection string.
        var options = new DbContextOptionsBuilder<TaxoraDb>()
            .UseNpgsql("Host=127.0.0.1;Port=55432;Database=discovery_ci;Username=postgres;Password=ci_only").Options;
        await using var db = new TaxoraDb(options);
        await db.Database.MigrateAsync();
        var user = Guid.NewGuid();
        var org = Guid.NewGuid();
        var other = Guid.NewGuid();
        var email = user+"@example.invalid";
        db.Users.Add(new TaxoraUser { Id=user, Email=email, NormalizedEmail=email.ToUpperInvariant() });
        db.Organizations.AddRange(new Organization { Id=org, DisplayName="A" },new Organization { Id=other, DisplayName="B" });
        await db.SaveChangesAsync();
        var config=new ConfigurationBuilder().AddInMemoryCollection().Build();
        using var services = new ServiceCollection()
            .AddLogging().AddSingleton<IHttpClientFactory,Embeddings>()
            .AddSingleton<IConfiguration>(config).BuildServiceProvider();
        var evidence = new ExpenseObservation("Inspektion av utrustning","Kontroll","Equipment inspection","new_category");
        var hint = System.Text.Json.JsonSerializer.Serialize(new PostingHint("unknown",null,evidence.Evidence,
            "unknown","bas-example-v2","receipt",false),new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        async Task<AccountingDocument> Upload(Guid tenant, string? description=null, string? quote=null)
        {
            var id=Guid.NewGuid();
            var doc=new AccountingDocument {
                Id=id,Revision=Guid.NewGuid(),OrganizationId=tenant,UploadedByUserId=user,Kind="receipt",
                FileName="synthetic.pdf",ContentType="application/pdf",ByteLength=10,ObjectKey="fixture/"+id,
                Sha256=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(id.ToByteArray())),
                AnalysisState="sorted",PostingHintState="done",Status="needs_review"
            };
            doc.PostingHintsJson=await ExpenseMemory.Observe(db,doc,hint,
                evidence with {Description=description??evidence.Description,Evidence=quote??evidence.Evidence},"fixture",services,default);
            db.AccountingDocuments.Add(doc);
            await db.SaveChangesAsync();
            return doc;
        }
        var original=await Upload(org);
        Task<AccountingDocument?> Save(Guid revision,string? name) => ExpenseMemory.Save(db,
            ExpenseMemory.Editable(db).Where(d=>d.Id==original.Id && d.OrganizationId==org && d.Revision==revision),
            user,"owner",name,default);
        var saved=await Save(original.Revision,"Teknisk kontroll") ?? throw new Exception("save failed");
        if (await Save(original.Revision,"Stale") != null) throw new Exception("stale revision accepted");
        var next=await Upload(org);
        if (ExpenseMemory.Read(next.PostingHintsJson)?.Decision.State!="matched") throw new Exception("no retrieval");
        if (ExpenseMemory.Read((await Upload(other)).PostingHintsJson)?.Decision.Candidates.Length!=0)
            throw new Exception("tenant isolation");
        if (await Save(saved.Revision,null)==null) throw new Exception("withdrawal failed");
        if (ExpenseMemory.Read((await Upload(org)).PostingHintsJson)?.Decision.State!="new_category")
            throw new Exception("stale memory or self-training");
        config["AccountingAI:ExpenseEmbeddings"]="true";
        config["AccountingAI:ApiKey"]="fixture";
        original=await Upload(org,"Inspektion av instrument");
        var learned=await Save(original.Revision,"Teknisk kontroll") ?? throw new Exception("no vector save");
        // Create 501 newer, unrelated reviewed examples. Copy only this synthetic CI document.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            WITH copies AS (
                INSERT INTO "AccountingDocuments"
                SELECT (jsonb_populate_record(NULL::"AccountingDocuments",to_jsonb(d) ||
                    jsonb_build_object('Id',gen_random_uuid(),'Revision',gen_random_uuid(),
                        'Sha256',md5(i::text),'ObjectKey','other/'||i))).*
                FROM "AccountingDocuments" d CROSS JOIN generate_series(1,501) i WHERE d."Id"={original.Id}
                RETURNING "Id","OrganizationId","Revision"
            )
            INSERT INTO "ExpenseTypeRevisions" ("OrganizationId","DocumentId","Revision","PreviousRevision",
                "ActorId","ActorRole","TypeId","Definition","Description","Space","Vector")
            SELECT c."OrganizationId",c."Id",c."Revision",gen_random_uuid(),{user},'owner',gen_random_uuid(),
                r."Definition",'Däckbyte',r."Space",ARRAY[0,1]::real[] || array_fill(0::real,ARRAY[254])
            FROM copies c CROSS JOIN "ExpenseTypeRevisions" r WHERE r."Revision"={learned.Revision}
            """);
        var similar=await Upload(org,"Instrumentbesiktning");
        if (ExpenseMemory.Read(similar.PostingHintsJson)?.Decision.State!="matched") throw new Exception("vector retrieval failed");
        await db.AccountingDocuments.Where(d=>d.OrganizationId==org && d.ObjectKey.StartsWith("other/"))
            .ExecuteUpdateAsync(s=>s.SetProperty(d=>d.ExcludedAt,(DateTimeOffset?)DateTimeOffset.UtcNow));
        var known=hint.Replace("\"unknown\"","\"vehicle_repair\"");
        if(!ExpenseMemory.IsEligible(known) || ExpenseMemory.IsEligible(known.Replace("vehicle_repair","complex")))
            throw new Exception("ordinary subtype gate");
        var broad=await ExpenseMemory.Observe(db,similar,known,evidence with {
            State="matched",Description="Instrumentbesiktning"},"fixture",services,default);
        if(ExpenseMemory.Read(broad)?.Decision.State!="matched" || !broad.Contains("vehicle_repair"))
            throw new Exception("known category obscured learned subtype");
        var handler=(Embeddings)services.GetRequiredService<IHttpClientFactory>();
        var requests=handler.Requests;
        var sensitive=await Upload(org,"Kontroll 850101-1234","Kontroll,\nDäck 205/55");
        var observed=ExpenseMemory.Read(sensitive.PostingHintsJson)?.Observation;
        if(handler.Requests!=requests+1 || handler.Input!="Kontroll" || handler.Input.Any(char.IsDigit) ||
            observed?.Description!="Kontroll" || observed.Evidence!="Kontroll, Däck 205/55")
            throw new Exception("description not filtered or evidence leaked/lost");
        requests=handler.Requests;
        if(ExpenseMemory.Read((await Upload(org,"850101-1234")).PostingHintsJson)?.Decision.State!="insufficient_evidence" ||
            handler.Requests!=requests) throw new Exception("numeric-only description sent");
        config["AccountingAI:ExpenseEmbeddingModel"]="text-embedding-3-large";
        var isolated=await Upload(org,"Instrumentbesiktning");
        if(handler.Model!="text-embedding-3-large" || ExpenseMemory.Read(isolated.PostingHintsJson)?.Decision.State!="new_category" ||
            ExpenseMemory.CurrentSpace(config)!="text-embedding-3-large/256" ||
            !(await ExpenseMemory.ActiveSpaceCounts(db,default)).Any(s=>s.Space=="text-embedding-3-small/256" && s.Count==1))
            throw new Exception("model configuration, space isolation or active space counts");
        config["AccountingAI:ExpenseEmbeddingModel"]="unsupported-fixture";
        requests=handler.Requests;
        var unavailable=await Upload(org,"Instrumentbesiktning");
        var exact=await Upload(org,"Inspektion av instrument");
        if(handler.Requests!=requests || ExpenseMemory.CurrentSpace(config)!=null ||
            ExpenseMemory.Read(unavailable.PostingHintsJson) is not { Space:null,Vector:null,Decision.State:"new_category" } ||
            ExpenseMemory.Read(exact.PostingHintsJson)?.Decision.State!="matched")
            throw new Exception("unsupported model must use exact matching without a request");
        config["AccountingAI:ExpenseEmbeddingModel"]=null;
        if (ExpenseMemory.Read((await Upload(org,"Däckbyte")).PostingHintsJson)?.Decision.State!="new_category")
            throw new Exception("negative transfer");
        if (ExpenseMemory.Read((await Upload(other,"Instrumentbesiktning")).PostingHintsJson)?.Decision.Candidates.Length!=0)
            throw new Exception("vector tenant isolation");
        if (await Save(learned.Revision,null)==null) throw new Exception("vector withdrawal");
        config["AccountingAI:ExpenseEmbeddings"]="false";
        original=await Upload(org);
        if(await Save(original.Revision,"Instrumentkontroll")==null) throw new Exception("nomination");
        Task<bool> Publish() => SharedExpensePatterns.Publish(db,user,"instrumentkontroll",
            "Kontroll","Inspektion av utrustning",default);
        if(await Publish()) throw new Exception("single organization must not publish");
        var second=await Upload(other);
        var secondActor=Guid.NewGuid();
        if(await ExpenseMemory.Save(db,ExpenseMemory.Editable(db).Where(d=>d.Id==second.Id && d.Revision==second.Revision),
            secondActor,"owner","Instrumentkontroll",default)==null) throw new Exception("second nomination");
        var third=Guid.NewGuid();
        db.Organizations.Add(new Organization {Id=third,DisplayName="C"});
        await db.SaveChangesAsync();
        config["AccountingAI:SharedExpensePatterns"]="true";
        if(ExpenseMemory.Read((await Upload(third)).PostingHintsJson)?.Decision.State!="new_category")
            throw new Exception("unpublished nomination leaked");
        if(!await Publish() || await Publish()) throw new Exception("publish once");
        var shared=ExpenseMemory.Read((await Upload(third)).PostingHintsJson)!.Decision.Candidates.Single();
        if(shared.Scope!="shared" || shared.Type.Name!="Kontroll" || shared.Source==second.Id ||
            !await SharedExpensePatterns.Revoke(db,user,shared.Source,default)) throw new Exception("shared boundary");
        if(ExpenseMemory.Read((await Upload(third)).PostingHintsJson)?.Decision.State!="new_category")
            throw new Exception("revoked pattern");
        original=await Upload(org);
        if(await Save(original.Revision,"Teknisk kontroll")==null)throw new Exception("second name");
        async Task<string?> State()=>ExpenseMemory.Read((await Upload(org)).PostingHintsJson)?.Decision.State;
        if(await State()!="ambiguous")throw new Exception("conflicting examples");
        var types=await ExpenseAliases.Types(db,org,default);
        var alias=types.Single(x=>x.Name=="Teknisk kontroll").Id;
        var target=types.Single(x=>x.Name=="Instrumentkontroll").Id;
        if(await ExpenseAliases.Merge(db,other,alias,target,user,default) ||
           !await ExpenseAliases.Merge(db,org,alias,target,user,default) ||
           await ExpenseAliases.Merge(db,org,target,alias,user,default)) throw new Exception("alias isolation or cycle");
        var link=(await ExpenseAliases.Active(db,org,default)).Single();
        if(await State()!="matched" || await ExpenseAliases.Undo(db,other,link.Id,user,default) ||
           !await ExpenseAliases.Undo(db,org,link.Id,user,default) || await State()!="ambiguous")
            throw new Exception("merge and undo");
        await AutoPostingShadowChecks.Database(db,user,org);
        await LearnedPlacementChecks.Database(db,user,org,other);
        Console.WriteLine("Expense discovery PostgreSQL integration passed.");
    }
}
