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
        return hint.TryGetProperty("category",out var category) && ExpenseCategoryPolicy.IsManualCorrectionCategory(category.GetString()) &&
            category.GetString() != "vehicle_lease" &&
            (!hint.TryGetProperty("loanIdentity",out var loan) || loan.ValueKind==JsonValueKind.Null);
    }

    private static string EmbeddingModel(IConfiguration config) =>
        config["AccountingAI:ExpenseEmbeddingModel"]?.Trim() is { Length: >0 } selected
            ? selected : "text-embedding-3-small";

    private static bool SupportsDimensions(string model) =>
        model is "text-embedding-3-small" or "text-embedding-3-large";

    internal static string? CurrentSpace(IConfiguration config) =>
        config.GetValue<bool>("AccountingAI:ExpenseEmbeddings") && SupportsDimensions(EmbeddingModel(config))
            ? EmbeddingModel(config) + "/256" : null;

    internal sealed class SpaceCount
    {
        public string? Space { get; set; }
        public long Count { get; set; }
    }

    internal static Task<List<SpaceCount>> ActiveSpaceCounts(TaxoraDb db,CancellationToken ct) =>
        db.Database.SqlQuery<SpaceCount>($"""
            SELECT "Space",count(*) AS "Count"
            FROM "CurrentExpenseExamples"
            GROUP BY "Space"
            ORDER BY "Space"
            """).ToListAsync(ct);

    // Returns no vector when embeddings are off, unsupported or unavailable; callers fall back to exact text.
    internal static async Task<(string? Space, float[]? Vector)> Embed(string text, IServiceProvider services, CancellationToken ct)
    {
        var config = services.GetRequiredService<IConfiguration>();
        if (!config.GetValue<bool>("AccountingAI:ExpenseEmbeddings")) return (null, null);
        var embeddingModel = EmbeddingModel(config);
        if (!SupportsDimensions(embeddingModel))
        {
            // Do not log the configured value: it may contain sensitive misconfigured data.
            services.GetRequiredService<ILoggerFactory>().CreateLogger("ExpenseMemory")
                .LogWarning("Unsupported expense embedding model. Use text-embedding-3-small or text-embedding-3-large. Using exact descriptions.");
            return (null, null);
        }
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
            if (values is { Length:256 } && values.All(float.IsFinite)) return (embeddingModel + "/256", values);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            services.GetRequiredService<ILoggerFactory>().CreateLogger("ExpenseMemory")
                .LogWarning("Expense embedding unavailable. Using exact descriptions. {Failure}",ex.GetType().Name);
        }
        return (null, null);
    }

    internal static async Task<string> Observe(TaxoraDb db, AccountingDocument doc, string hint,
        ExpenseObservation observation, string model, IServiceProvider services, CancellationToken ct)
    {
        string? space = null;
        float[]? vector = null;
        var examples = new List<ExpenseExample>();
        observation = observation with {
            Description=ExpenseDiscovery.SafeText(observation.Description),
            Evidence=ExpenseDiscovery.CleanEvidence(observation.Evidence)
        };
        var precise=observation.State=="matched";
        if (precise) observation=observation with { State="new_category" };
        if (observation is { State:"new_category", Description: {} text, Evidence:not null })
        {
            // Only the filtered description leaves this boundary; never the source quote (Evidence).
            (space, vector) = await Embed(text, services, ct);

            // Select the latest event *before* excluding withdrawals. Never revive an older name.
            // Rank all active examples first, then bound the response by distinct types.
            // PostgreSQL real[] keeps this portable without requiring an extension on existing databases.
            var sources = await db.Database.SqlQuery<MemoryRow>($"""
                WITH active AS (
                    SELECT e.* FROM "CurrentExpenseExamples" e
                    JOIN "AccountingDocuments" d ON d."Id"=e."DocumentId" AND d."OrganizationId"=e."OrganizationId"
                    WHERE e."OrganizationId"={doc.OrganizationId} AND e."DocumentId"<>{doc.Id}
                      AND d."Sha256"<>{doc.Sha256}
                ), canonical AS (
                    SELECT DISTINCT ON ("TypeId") "TypeId","Definition"
                    FROM active ORDER BY "TypeId","Sequence" DESC
                ), ranked AS (
                    SELECT r."OrganizationId",r."DocumentId",coalesce(c."TypeId",r."TypeId") AS "TypeId",
                           coalesce(c."Definition",r."Definition")::text AS "Definition",
                           r."Description",r."Space",r."Vector",
                           CASE WHEN lower(r."Description")=lower({text}) THEN 1.0
                                WHEN r."Space"=CAST({space} AS text) AND r."Vector" IS NOT NULL THEN (
                                    SELECT sum(x::double precision*y) /
                                        nullif(sqrt(sum(x::double precision*x)*sum(y::double precision*y)),0)
                                    FROM unnest(r."Vector",CAST({vector} AS real[])) AS pair(x,y)
                                ) ELSE 0 END AS score
                    FROM active r
                    LEFT JOIN "ExpenseTypeAliases" a ON a."OrganizationId"=r."OrganizationId"
                        AND a."Alias"=r."TypeId" AND a."RevokedAt" IS NULL
                    LEFT JOIN canonical c ON c."TypeId"=a."Target"
                ), best AS (
                    SELECT DISTINCT ON ("TypeId") * FROM ranked WHERE score>0
                    ORDER BY "TypeId",score DESC,"DocumentId"
                )
                SELECT "OrganizationId","DocumentId","Definition","Description","Space","Vector"
                FROM best ORDER BY score DESC,"DocumentId" LIMIT 5
                """).ToListAsync(ct);
            foreach (var source in sources)
                if (JsonSerializer.Deserialize<LocalExpenseType>(source.Definition,Options) is {} type)
                    examples.Add(new(source.OrganizationId,source.DocumentId,type,source.Description,source.Space,source.Vector));
        }
        var decision = ExpenseDiscovery.Decide(doc.OrganizationId,doc.Id,observation,space,vector,examples);
        if (decision.State=="new_category" && services.GetRequiredService<IConfiguration>().GetValue<bool>("AccountingAI:SharedExpensePatterns"))
            decision = await SharedExpensePatterns.Fallback(db,decision,observation.Description!,ct);
        // Do not open a review case for every precise ordinary purchase.
        if (precise && decision.State is not ("matched" or "ambiguous")) return hint;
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
            !IsEligible(doc.PostingHintsJson) || DocumentAssessment.ReadHint(doc) is not { IsTestDocument:false,Allocation:null,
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
