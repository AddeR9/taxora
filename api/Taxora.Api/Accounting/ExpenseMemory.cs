using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;

namespace Taxora.Api.Accounting;

// The historical hint stays readable by existing clients. Learning is opt-in per example.
internal static class ExpenseMemory
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    private const string Key = "expenseDiscovery";
    internal static ExpenseDiscovery? Read(string? hint)
    {
        if (hint == null || !hint.Contains(Key, StringComparison.Ordinal)) return null;
        try
        {
            using var json = JsonDocument.Parse(hint);
            return json.RootElement.TryGetProperty(Key, out var item) ? item.Deserialize<ExpenseDiscovery>(Options) : null;
        }
        catch (JsonException) { return null; }
    }

    internal static string Write(string hint, ExpenseDiscovery value)
    {
        var node = JsonNode.Parse(hint)!.AsObject();
        node[Key] = JsonSerializer.SerializeToNode(value, Options);
        return node.ToJsonString();
    }

    internal static object? View(AccountingDocument doc)
    {
        if (doc.Status != "needs_review" || doc.PostingJson != null || doc.ReviewedAt != null ||
            doc.ExcludedAt != null || Read(doc.PostingHintsJson) is not { } data) return null;
        return new {
            data.Observation.Description, data.Observation.Evidence, data.Observation.Parent,
            state = data.History.Length > 0 ? data.Current == null ? "dismissed" : "reviewed" : data.Decision.State,
            name = data.History.Length > 0 ? data.Current?.Name :
                data.Decision.State == "matched" ? data.Decision.Candidates.FirstOrDefault()?.Type.Name : null,
            editable = data.Observation is { State:"new_category", Description:not null, Evidence:not null }
        };
    }

    internal static bool IsEligible(string? json)
    {
        if (json == null) return false;
        using var root = JsonDocument.Parse(json);
        var hint=root.RootElement;
        return hint.TryGetProperty("category",out var category) && category.GetString()=="unknown" &&
            (!hint.TryGetProperty("loanIdentity",out var loan) || loan.ValueKind==JsonValueKind.Null);
    }

    internal static async Task<string> Observe(TaxoraDb db, AccountingDocument doc, string hint,
        ExpenseObservation observation, string model, IServiceProvider services, CancellationToken ct)
    {
        string? space = null;
        float[]? vector = null;
        var examples = new List<ExpenseExample>();
        if (observation is { State:"new_category", Description: {} text, Evidence:not null })
        {
            var config = services.GetRequiredService<IConfiguration>();
            if (config.GetValue<bool>("AccountingAI:ExpenseEmbeddings"))
            {
                const string embeddingModel = "text-embedding-3-small";
                try
                {
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    limit.CancelAfter(TimeSpan.FromSeconds(6));
                    using var request = new HttpRequestMessage(HttpMethod.Post,"https://api.openai.com/v1/embeddings");
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",config["AccountingAI:ApiKey"]);
                    request.Content = JsonContent.Create(new { model=embeddingModel, input=text, dimensions=256 });
                    using var response = await services.GetRequiredService<IHttpClientFactory>()
                        .CreateClient("accounting-ai").SendAsync(request,limit.Token);
                    response.EnsureSuccessStatusCode();
                    using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(limit.Token));
                    var values = body.RootElement.GetProperty("data")[0].GetProperty("embedding").Deserialize<float[]>();
                    if (values is { Length:256 } && values.All(float.IsFinite))
                    {
                        space=embeddingModel + "/256"; vector=values;
                    }
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    services.GetRequiredService<ILoggerFactory>().CreateLogger("ExpenseMemory")
                        .LogWarning("Expense embedding unavailable. Using exact descriptions. {Failure}",ex.GetType().Name);
                }
            }

            // Select the latest event *before* excluding withdrawals. Never revive an older name.
            var sources = await db.Database.SqlQuery<MemoryRow>($"""
                SELECT latest."OrganizationId",latest."DocumentId",latest."Definition"::text AS "Definition",
                       latest."Description",latest."Space",latest."Vector"
                FROM (
                    SELECT DISTINCT ON ("DocumentId") *
                    FROM "ExpenseTypeRevisions"
                    WHERE "OrganizationId"={doc.OrganizationId} AND "DocumentId"<>{doc.Id}
                    ORDER BY "DocumentId","Sequence" DESC
                ) latest
                JOIN "AccountingDocuments" d ON d."Id"=latest."DocumentId" AND d."OrganizationId"=latest."OrganizationId"
                WHERE latest."TypeId" IS NOT NULL AND d."ExcludedAt" IS NULL AND d."Sha256"<>{doc.Sha256}
                  AND d."PostingHintsJson"::text LIKE '%"expenseDiscovery"%'
                ORDER BY (latest."Description"={text}) DESC, latest."Sequence" DESC LIMIT 500
                """).ToListAsync(ct);
            foreach (var source in sources)
                if (JsonSerializer.Deserialize<LocalExpenseType>(source.Definition,Options) is {} type)
                    examples.Add(new(source.OrganizationId,source.DocumentId,type,source.Description,source.Space,source.Vector));
        }
        var decision = ExpenseDiscovery.Decide(doc.OrganizationId,doc.Id,observation,space,vector,examples);
        if (decision.State=="new_category" && services.GetRequiredService<IConfiguration>().GetValue<bool>("AccountingAI:SharedExpensePatterns"))
            decision = await SharedExpensePatterns.Fallback(db,decision,observation.Description!,ct);
        return Write(hint,new(observation,model,space,vector,decision,[]));
    }

    private sealed class MemoryRow
    {
        public Guid OrganizationId {get;set;}
        public Guid DocumentId {get;set;}
        public string Definition {get;set;} = "";
        public string Description {get;set;} = "";
        public string? Space {get;set;}
        public float[]? Vector {get;set;}
    }

    internal static IQueryable<AccountingDocument> Editable(TaxoraDb db) =>
        db.AccountingDocuments.Where(d => d.ExcludedAt == null && d.Status == "needs_review" &&
            d.AnalysisState == "sorted" && d.PostingHintState == "done" && d.PostingJson == null &&
            d.ReviewedAt == null && d.IncomeStatementJson == null && d.PostingHintsJson != null &&
            d.PostingHintsJson.Contains("expenseDiscovery") &&
            !db.BankDocumentLinks.Any(l => l.DocumentId == d.Id) &&
            !db.SettlementDocuments.Any(s => s.OrganizationId == d.OrganizationId && s.DocumentId == d.Id) &&
            !db.PaymentAllocations.Any(a => a.OrganizationId == d.OrganizationId && a.DocumentId == d.Id) &&
            !db.AccountingEvents.Any(e => e.OrganizationId == d.OrganizationId && e.DocumentId == d.Id));

    internal static async Task<AccountingDocument?> Save(TaxoraDb db,IQueryable<AccountingDocument> target,Guid actor,
        string role,string? label,CancellationToken ct)
    {
        var doc = await target.AsNoTracking().SingleOrDefaultAsync(ct);
        if (doc == null || Read(doc.PostingHintsJson) is not {} data ||
            DocumentAssessment.ReadHint(doc) is not { Category:"unknown",IsTestDocument:false,Allocation:null,
                LeaseConfirmation:null,LoanConfirmation:null,LoanIdentity:null,OwnerCategoryCorrection:null }) return null;
        if (role == "admin" && data.History.Length != 0) return null;
        var next = data.Correct(doc.OrganizationId,actor,role,label,DateTimeOffset.UtcNow);
        if (next == null) return null;
        var json = Write(doc.PostingHintsJson!,next);
        var revision = Guid.NewGuid();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await target.ExecuteUpdateAsync(s => s.SetProperty(d => d.PostingHintsJson,json)
            .SetProperty(d => d.Revision,revision),ct) != 1) return null;
        var definition = next.Current == null ? null : JsonSerializer.Serialize(next.Current,Options);
        var vector = next.Current == null ? null : data.Vector;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "ExpenseTypeRevisions"
                ("OrganizationId","DocumentId","Revision","PreviousRevision","ActorId","ActorRole",
                 "TypeId","Definition","Description","Space","Vector")
            VALUES ({doc.OrganizationId},{doc.Id},{revision},{doc.Revision},{actor},{role},
                {next.Current?.Id},CAST({definition} AS jsonb),{data.Observation.Description},{data.Space},CAST({vector} AS real[]))
            """,ct);
        await tx.CommitAsync(ct);
        doc.PostingHintsJson=json;
        doc.Revision=revision;
        return doc;
    }
}
