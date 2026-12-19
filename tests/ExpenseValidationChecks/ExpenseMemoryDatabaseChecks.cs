using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Taxora.Api.Accounting;
using Taxora.Api.Data;

internal static class ExpenseMemoryDatabaseChecks
{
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
        using var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build()).BuildServiceProvider();
        var evidence = new ExpenseObservation("Inspektion av utrustning","Kontroll","Equipment inspection","new_category");
        var hint = System.Text.Json.JsonSerializer.Serialize(new PostingHint("unknown",null,evidence.Evidence,
            "unknown","bas-example-v2","receipt",false),new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        async Task<AccountingDocument> Upload(Guid tenant)
        {
            var id=Guid.NewGuid();
            var doc=new AccountingDocument {
                Id=id,Revision=Guid.NewGuid(),OrganizationId=tenant,UploadedByUserId=user,Kind="receipt",
                FileName="synthetic.pdf",ContentType="application/pdf",ByteLength=10,ObjectKey="fixture/"+id,
                Sha256=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(id.ToByteArray())),
                AnalysisState="sorted",PostingHintState="done",Status="needs_review"
            };
            doc.PostingHintsJson=await ExpenseMemory.Observe(db,doc,hint,evidence,"fixture",services,default);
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
        Console.WriteLine("Expense discovery PostgreSQL integration passed.");
    }
}
