using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Data;

namespace Taxora.Api.Admin;

// Existing admin group grants these routes to MFA-authenticated superadmins only.
public static class AdminDocumentDiagnostics
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public sealed record RetryInput(Guid Revision, bool Confirmed);
    private static IQueryable<AccountingDocument> Active(TaxoraDb db) =>
        db.AccountingDocuments.AsNoTracking().Where(d => d.ExcludedAt == null);
    private static PostingHint? Hint(AccountingDocument d) => DocumentAssessment.ReadHint(d);
    private static bool CanRetry(AccountingDocument d, PostingHint? h) =>
        ExpenseMemory.Read(d.PostingHintsJson)?.History.Length is not > 0 &&
        d.Status == "needs_review" && d.PostingJson == null && d.IncomeStatementJson == null &&
        d.AnalysisState == "sorted" && d.PostingHintState is not ("processing" or "queued") &&
        h?.Allocation is null && h?.LoanConfirmation is null && h?.LeaseConfirmation is null && h?.IsTestDocument != true &&
        (d.PostingHintsJson == null || h != null) &&
        d.ContentType is ("application/pdf" or "image/jpeg" or "image/png" or "image/webp");
    private static string Route(AccountingDocument d, PostingHint? h, string[] issues, bool unplaced = false) =>
        CanCorrect(d,h,unplaced)?"admin_action":AdminWorkRouting.Classify(d.Status,d.PostingJson != null,d.AnalysisState,d.PostingHintState,
            d.Kind is ("invoice" or "receipt") && d.IncomeStatementJson == null && d.AnalysisState is not ("manual_akarnet" or "income_review"),
            h?.IsTestDocument == true,issues);

    private sealed record ProblemGroup(string Key,string Supplier,string Kind,string Issue,int Count);
    private static string GroupKey(WorkItem item) => AdminWorkRouting.ProblemKey(item.Supplier,item.Kind,item.PrimaryIssue);
    // "unplaced": learned placement tried this exact revision and made no proposal.
    internal static bool CanCorrect(AccountingDocument d, PostingHint? h, bool unplaced = false) =>
        d.ExcludedAt==null && d.Status == "needs_review" && d.PostingJson == null && d.IncomeStatementJson == null &&
        d.AnalysisState is not ("manual_akarnet" or "income_review" or "queued" or "processing") &&
        d.PostingHintState is not ("queued" or "processing") &&
        (d.AnalysisState == "failed" || d.PostingHintState == "failed" ||
         (d.Kind=="other" && d.AnalysisState=="sorted" && d.Period==null && (d.Supplier==null||d.GrossAmount==null)) ||
         (unplaced && d.Kind is ("receipt" or "invoice") && d.AnalysisState=="sorted" && d.PostingHintState=="done")) &&
        h?.Allocation is null && h?.LoanConfirmation is null && h?.LeaseConfirmation is null && h?.IsTestDocument!=true &&
        (d.PostingHintsJson == null || h != null) && !ProtectedHint(d.PostingHintsJson) &&
        d.ContentType is ("application/pdf" or "image/jpeg" or "image/png" or "image/webp");

    private static bool ProtectedHint(string? json)
    {
        if(json is null)return false;
        try
        {
            using var parsed=JsonDocument.Parse(json);
            return parsed.RootElement.ValueKind!=JsonValueKind.Object ||
                new[]{"ownerCategoryCorrection","allocation","loanConfirmation","leaseConfirmation"}.Any(k=>
                    parsed.RootElement.TryGetProperty(k,out var value)&&value.ValueKind!=JsonValueKind.Null);
        }
        catch(JsonException){return true;}
    }

    private sealed record WorkItem(Guid Id,string Organization,string FileName,string? Supplier,
        string Kind,string Status,DateOnly? Period,DateTimeOffset CreatedAt,string AnalysisState,
        string? PostingHintState,string[] Issues,string Work,string PrimaryIssue,string? Agency=null);
    // Customers with an accounting agency get their own list so they don't fill the admin queue.
    internal static async Task<Dictionary<Guid,string>> AgencyLinks(TaxoraDb db,CancellationToken ct) =>
        (await (from l in db.AgencyClientLinks.AsNoTracking() join a in db.AccountingAgencies.AsNoTracking() on l.AgencyId equals a.Id
            where l.Status=="active" && l.OrganizationId!=null orderby l.OrganizationId,a.Name select new { OrganizationId=l.OrganizationId!.Value,a.Name }).ToListAsync(ct))
        .GroupBy(x=>x.OrganizationId).ToDictionary(g=>g.Key,g=>g.First().Name);
    private static WorkItem Item(AccountingDocument d,string organization,Dictionary<Guid,LearnedPlacementStore.Attempt>? unplaced=null,
        Dictionary<Guid,string>? agencies=null)
    {
        var hint=Hint(d);var issues=DocumentAssessment.Evaluate(d).ReviewIssues.ToArray();
        var notPlaced=IsUnplaced(d,unplaced);
        if(notPlaced && !issues.Contains("not_placed"))issues=[..issues,"not_placed"];
        var agency=agencies?.GetValueOrDefault(d.OrganizationId);
        var work=Route(d,hint,issues,notPlaced);
        if(agency is not null && work is "admin_action" or "special_review")work="agency";
        return new(d.Id,organization,d.FileName,d.Supplier,d.Kind,d.Status,d.Period,d.CreatedAt,
            d.AnalysisState,d.PostingHintState,issues,work,AdminWorkRouting.PrimaryIssue(issues),agency);
    }
    private static bool IsUnplaced(AccountingDocument d,Dictionary<Guid,LearnedPlacementStore.Attempt>? unplaced) =>
        unplaced is not null && unplaced.TryGetValue(d.Id,out var attempt) && attempt.Revision==d.Revision;

    internal static async Task<object> Overview(TaxoraDb db,bool placement,CancellationToken ct)
    {
        var organizations=await db.Organizations.CountAsync(ct);
        var agencies=await db.AccountingAgencies.CountAsync(ct);
        var failedDocuments=await AdminEndpoints.Exceptions(db,placement).CountAsync(ct);
        var unplaced=placement?await LearnedPlacementStore.Unplaced(db,ct):null;
        var agencyLinks=await AgencyLinks(db,ct);
        int documents=0,interpreted=0,analysisFailed=0,adminAction=0,ownerAction=0,specialReview=0,processing=0,agencyWork=0;
        var attention=new List<WorkItem>();
        // Stream once for exact counts without retaining every document in memory.
        var rows=from d in Active(db) join o in db.Organizations.AsNoTracking() on d.OrganizationId equals o.Id
            orderby d.CreatedAt descending,d.Id select new { doc=d,organization=o.DisplayName };
        await foreach(var row in rows.AsAsyncEnumerable().WithCancellation(ct))
        {
            var d=row.doc;documents++;
            if(d.AnalysisState=="failed")analysisFailed++;
            else if(d.AnalysisModel != null && d.AnalysisState is ("sorted" or "review"))interpreted++;
            var item=Item(d,row.organization,unplaced,agencyLinks);
            switch(item.Work)
            {
                case "admin_action": adminAction++;if(attention.Count<5)attention.Add(item);break;
                case "owner_action":ownerAction++;break;
                case "special_review":specialReview++;break;
                case "processing":processing++;break;
                case "agency":agencyWork++;break;
            }
        }
        var attempts=interpreted+analysisFailed;
        var placementReview=placement?(await LearnedPlacementStore.Health(db,ct)).Count(r=>
            Taxora.Domain.Accounting.PlacementKnowledgeHealth.NeedsReview(new(r.Proposals,r.Accepted,r.Rejected,r.Open,
                r.Organizations,r.RejectingOrganizations),r.RevokedAt is null)):(int?)null;
        var placementSuggestions=placement?(await LearnedPlacementStore.Suggestions(db,ct)).Count:(int?)null;
        return new { organizations,agencies,documents,failedDocuments,interpreted,analysisFailed,
            interpretationRate=attempts==0?(decimal?)null:Math.Round(100m*interpreted/attempts,1),
            adminAction,ownerAction,specialReview,processing,agencyWork,attention,placementReview,placementSuggestions };
    }

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/documents", async (TaxoraDb db, IConfiguration config, string? q, int? page, string? state, string? problem, CancellationToken ct) =>
        {
            var term = (q ?? "").Trim().ToLowerInvariant();
            if (term.Length > 100 || state is not (null or "" or "all" or "needs_review" or "reviewed" or "failed" or "processing" or "admin_action" or "owner_action" or "special_review" or "agency")) return Results.BadRequest();
            if (!string.IsNullOrEmpty(problem) && (state != "admin_action" || problem.Length != 64 || !problem.All(Uri.IsHexDigit))) return Results.BadRequest();
            var query = Active(db);
            if (state == "needs_review") query = query.Where(d=>d.Status == "needs_review");
            if (state == "reviewed") query = query.Where(d=>d.Status == "reviewed");
            if (state == "failed") query = query.Where(d=>d.AnalysisState == "failed" || d.PostingHintState == "failed");
            if (state == "processing") query = query.Where(d=>d.AnalysisState == "queued" || d.AnalysisState == "processing" || d.PostingHintState == "queued" || d.PostingHintState == "processing");
            if (term.Length > 0) query = query.Where(d=>d.FileName.ToLower().Contains(term) ||
                (d.Supplier != null && d.Supplier.ToLower().Contains(term)) ||
                db.Organizations.Any(o=>o.Id == d.OrganizationId && o.DisplayName.ToLower().Contains(term)));
            var index = Math.Clamp(page ?? 1,1,100000);
            var unplaced = AdminEndpoints.PlacementEnabled(config) ? await LearnedPlacementStore.Unplaced(db,ct) : null;
            var agencies = await AgencyLinks(db,ct);
            var rows = from d in query join o in db.Organizations.AsNoTracking() on d.OrganizationId equals o.Id
                orderby d.CreatedAt descending,d.Id select new { doc=d, organization=o.DisplayName };
            if(state is "admin_action" or "owner_action" or "special_review" or "agency")
            {
                int count=0;var items=new List<WorkItem>();
                var groups = new Dictionary<string,ProblemGroup>(StringComparer.Ordinal);
                await foreach(var row in rows.AsAsyncEnumerable().WithCancellation(ct))
                {
                    var item=Item(row.doc,row.organization,unplaced,agencies);
                    if(item.Work!=state)continue;
                    if(state=="admin_action")
                    {
                        var key=GroupKey(item);
                        if(groups.TryGetValue(key,out var existing))groups[key]=existing with { Count=existing.Count+1 };
                        else groups[key]=new(key,string.IsNullOrWhiteSpace(item.Supplier)?"Okänd leverantör":item.Supplier.Trim(),item.Kind,item.PrimaryIssue,1);
                        if(!string.IsNullOrEmpty(problem) && !string.Equals(key,problem,StringComparison.OrdinalIgnoreCase))continue;
                    }
                    if(count >= (index-1)*50 && items.Count<50)items.Add(item);
                    count++;
                }
                return Results.Ok(new {items,total=count,page=index,groupCount=groups.Count,
                    groups=groups.Values.OrderByDescending(g=>g.Count).ThenBy(g=>g.Key,StringComparer.Ordinal).Take(20).ToArray()});
            }
            var total=await query.CountAsync(ct);
            var selected=await rows.Skip((index-1)*50).Take(50).ToListAsync(ct);
            return Results.Ok(new {items=selected.Select(r=>Item(r.doc,r.organization,unplaced,agencies)),total,page=index});
        });
        group.MapGet("/documents/{id:guid}", async (Guid id,TaxoraDb db,IAccountingAnalyzer analyzer,IConfiguration config,CancellationToken ct) =>
        {
            var row = await (from document in Active(db) join o in db.Organizations.AsNoTracking() on document.OrganizationId equals o.Id
                where document.Id == id select new { doc=document,organization=o.DisplayName }).SingleOrDefaultAsync(ct);
            if (row is null) return Results.NotFound();
            var d = row.doc; var h = Hint(d);
            var assessment = DocumentAssessment.Evaluate(d);
            var attempt = AdminEndpoints.PlacementEnabled(config) ? await LearnedPlacementStore.AttemptFor(db,d.Id,d.Revision,ct) : null;
            var unplaced = attempt is not null;
            var issues = assessment.ReviewIssues.ToArray();
            if (unplaced) issues = [..issues,"not_placed"];
            var portalAssessment = DocumentReadModel.Describe(d);
            var agency = (await AgencyLinks(db,ct)).GetValueOrDefault(d.OrganizationId);
            var work = Route(d,h,issues,unplaced);
            if (agency is not null && work is "admin_action" or "special_review") work = "agency";
            return Results.Ok(new { d.Id,row.organization,d.FileName,d.ContentType,d.Kind,d.Status,d.Period,d.DocumentDate,
                d.Supplier,d.Currency,d.GrossAmount,d.VatAmount,d.AnalysisState,d.PostingHintState,d.AnalysisModel,
                d.AIInputTokens,d.AIOutputTokens,d.HintInputTokens,d.HintOutputTokens,d.Revision,
                hasPosting=assessment.HasPosting, hint=h, issues, work, agency, assessment, dates=portalAssessment.Dates, supplierIdentity=portalAssessment.SupplierIdentity, portalAssessment,
                canRetry=analyzer.Enabled && CanRetry(d,h), canCorrect=CanCorrect(d,h,unplaced), placementReasons=attempt?.Reasons,
                canPost=AdminManualPosting.CanPost(d,h), postingCategories=ManualPostingWriter.Categories(),
                learnEnabled=AdminEndpoints.PlacementEnabled(config),
                primaryIssue=AdminWorkRouting.PrimaryIssue(issues),
                canPreview=d.ContentType is ("application/pdf" or "image/jpeg" or "image/png" or "image/webp") });
        });
        group.MapGet("/documents/{id:guid}/original", async (Guid id,HttpContext http,TaxoraDb db,
            IAccountingObjectStore store,IConfiguration config,CancellationToken ct) =>
        {
            var d = await Active(db).SingleOrDefaultAsync(d=>d.Id==id,ct);
            if (d is null) return Results.NotFound();
            if (d.ContentType is not ("application/pdf" or "image/jpeg" or "image/png" or "image/webp")) return Results.StatusCode(415);
            if (!store.IsConfigured) return Results.StatusCode(503);
            var bytes=await store.ReadAsync(d.ObjectKey,ct);
            if (bytes.LongLength!=d.ByteLength || Convert.ToHexString(SHA256.HashData(bytes))!=d.Sha256)
                return Results.Problem("Originalets integritet kunde inte verifieras.");
            if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier),out var actor) ||
                await AdminSession.ActiveRole(http,actor,config)!="superadmin") return Results.StatusCode(403);
            if (!await Active(db).AnyAsync(x=>x.Id==id && x.Revision==d.Revision,ct)) return Results.Conflict();
            http.Response.Headers["X-Content-Type-Options"]="nosniff";
            return Results.File(bytes,d.ContentType,d.FileName);
        });
        // Re-run classification and line extraction through the legacy hint worker, preserving existing metadata.
        group.MapPost("/documents/{id:guid}/retry", async (Guid id,RetryInput input,HttpContext http,TaxoraDb db,
            IAntiforgery csrf,IAccountingAnalyzer analyzer,CancellationToken ct) =>
        {
            if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier),out var actor)) return Results.Unauthorized();
            if (!input.Confirmed || !await csrf.IsRequestValidAsync(http)) return Results.BadRequest();
            if (!analyzer.Enabled) return Results.Conflict(new { message="AI-tolkning är inte aktiverad." });
            var target=Active(db).Where(d=>d.Id==id && d.Revision==input.Revision);
            var d=await target.SingleOrDefaultAsync(ct);
            if (d is null || !CanRetry(d,Hint(d))) return Results.Conflict(new { message="Underlaget kan inte tolkas om i nuvarande status." });
            var next=Guid.NewGuid();var now=DateTimeOffset.UtcNow;
            var before=JsonSerializer.Serialize(new { d.Revision,d.AnalysisState,d.PostingHintState,d.PostingHintsJson },JsonOptions);
            var after=JsonSerializer.Serialize(new { Revision=next,d.AnalysisState,PostingHintState="queued",d.PostingHintsJson },JsonOptions);
            await using var tx=await db.Database.BeginTransactionAsync(ct);
            var count=await target.Where(x=>x.Status=="needs_review" && x.PostingJson==null && x.IncomeStatementJson==null &&
                x.AnalysisState=="sorted" && x.PostingHintState==d.PostingHintState)
                .ExecuteUpdateAsync(s=>s.SetProperty(x=>x.PostingHintState,"queued")
                    .SetProperty(x=>x.PostingHintStartedAt,(DateTimeOffset?)null).SetProperty(x=>x.Revision,next),ct);
            if (count!=1) return Results.Conflict();
            var reason="Begärt ny AI-klassificering";
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "AdminDocumentCorrections" ("Id","DocumentId","ActorId","CreatedAt","PreviousRevision","NextRevision","BeforeJson","AfterJson","Reason")
                VALUES ({Guid.NewGuid()},{id},{actor},{now},{input.Revision},{next},{before},{after},{reason})
                """,ct);
            await tx.CommitAsync(ct);
            return Results.Ok(new { revision=next,message="Underlaget har lagts i kö för ny klassificering." });
        }).RequireRateLimiting("profile-update");
    }
}
