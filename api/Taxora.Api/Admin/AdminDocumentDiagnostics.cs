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
    private static PostingHint? Hint(AccountingDocument d)
    {
        try { return d.PostingHintsJson is null ? null : JsonSerializer.Deserialize<PostingHint>(d.PostingHintsJson, JsonOptions); }
        catch (JsonException) { return null; }
    }
    private static bool CanRetry(AccountingDocument d, PostingHint? h) =>
        d.Status == "needs_review" && d.PostingJson == null && d.IncomeStatementJson == null &&
        d.AnalysisState == "sorted" && d.PostingHintState is not ("processing" or "queued") &&
        h?.Allocation is null && h?.LoanConfirmation is null && h?.LeaseConfirmation is null && h?.IsTestDocument != true &&
        (d.PostingHintsJson == null || h != null) &&
        d.ContentType is ("application/pdf" or "image/jpeg" or "image/png" or "image/webp");
    private static string[] Issues(AccountingDocument d, PostingHint? h)
    {
        var issues = new HashSet<string>();
        if (d.AnalysisState == "failed") issues.Add("analysis_failed");
        if (d.PostingHintState == "failed") issues.Add("posting_failed");
        if (d.AnalysisState is ("queued" or "processing") || d.PostingHintState is ("queued" or "processing"))
        { issues.Add("processing"); return issues.ToArray(); }
        if (d.AnalysisState == "manual_akarnet" || d.IncomeStatementJson != null || d.AnalysisState == "income_review" ||
            d.PostingJson != null || d.Status == "reviewed") return issues.ToArray();
        if (d.Period is null) issues.Add("missing_period");
        if (h is null) issues.Add("missing_hint");
        else
        {
            if (h.IsTestDocument) issues.Add("test_document");
            if (h.DocumentKind != d.Kind) issues.Add("kind_mismatch");
            if (h.Category is "complex" or "unknown" || h.ExpenseAccount is null) issues.Add("special_classification");
            if (LeaseRules.IsLease(h.Category,h.InvoiceLines)) issues.Add("lease_review");
            if (h.InvoiceLines is null) issues.Add("missing_lines");
            else
            {
                foreach (var issue in h.InvoiceLines.Issues) issues.Add(issue);
                if (d.GrossAmount is decimal gross && InvoiceLineValidation.Assess(h.InvoiceLines.Lines.ToArray(), gross) is { } check)
                    foreach (var issue in check.Issues) issues.Add(issue);
                if (InvoiceAllocationRules.NeedsAllocation(h.InvoiceLines,h.Category) && h.Allocation is null) issues.Add("allocation_required");
                if (h.InvoiceLines.Lines.Any(l => l.Nature == "loan_principal")) issues.Add("loan_review");
            }
        }
        if (d.Kind is "invoice" or "receipt")
        {
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow,"Europe/Stockholm").DateTime);
            foreach (var issue in ExpenseDocumentValidation.Validate(d.Kind,d.DocumentDate,d.Supplier,d.Currency,
                d.GrossAmount,d.VatAmount,d.AnalysisState == "review",h?.IsTestDocument == true,today).Issues) issues.Add(issue);
        }
        return issues.OrderBy(x=>x).ToArray();
    }
    private static string Route(AccountingDocument d, PostingHint? h, string[] issues) =>
        AdminWorkRouting.Classify(d.Status,d.PostingJson != null,d.AnalysisState,d.PostingHintState,
            d.Kind is ("invoice" or "receipt") && d.IncomeStatementJson == null && d.AnalysisState is not ("manual_akarnet" or "income_review"),
            h?.IsTestDocument == true,issues);

    private sealed record ProblemGroup(string Key,string Supplier,string Kind,string Issue,int Count);
    private static string GroupKey(WorkItem item) => AdminWorkRouting.ProblemKey(item.Supplier,item.Kind,item.PrimaryIssue);
    private static bool CanCorrect(AccountingDocument d, PostingHint? h) =>
        d.Status == "needs_review" && d.PostingJson == null && d.IncomeStatementJson == null &&
        d.AnalysisState is not ("manual_akarnet" or "queued" or "processing") &&
        d.PostingHintState is not ("queued" or "processing") &&
        (d.AnalysisState == "failed" || d.PostingHintState == "failed") &&
        h?.Allocation is null && h?.LoanConfirmation is null && h?.LeaseConfirmation is null && (d.PostingHintsJson == null || h != null) &&
        d.ContentType is ("application/pdf" or "image/jpeg" or "image/png" or "image/webp");

    private sealed record WorkItem(Guid Id,string Organization,string FileName,string? Supplier,
        string Kind,string Status,DateOnly? Period,DateTimeOffset CreatedAt,string AnalysisState,
        string? PostingHintState,string[] Issues,string Work,string PrimaryIssue);
    private static WorkItem Item(AccountingDocument d,string organization)
    {
        var hint=Hint(d);var issues=Issues(d,hint);
        return new(d.Id,organization,d.FileName,d.Supplier,d.Kind,d.Status,d.Period,d.CreatedAt,
            d.AnalysisState,d.PostingHintState,issues,Route(d,hint,issues),AdminWorkRouting.PrimaryIssue(issues));
    }

    internal static async Task<object> Overview(TaxoraDb db,CancellationToken ct)
    {
        var organizations=await db.Organizations.CountAsync(ct);
        var agencies=await db.AccountingAgencies.CountAsync(ct);
        var failedDocuments=await AdminEndpoints.Exceptions(db).CountAsync(ct);
        int documents=0,interpreted=0,analysisFailed=0,adminAction=0,ownerAction=0,specialReview=0,processing=0;
        var attention=new List<WorkItem>();
        // Stream once for exact counts without retaining every document in memory.
        var rows=from d in Active(db) join o in db.Organizations.AsNoTracking() on d.OrganizationId equals o.Id
            orderby d.CreatedAt descending,d.Id select new { doc=d,organization=o.DisplayName };
        await foreach(var row in rows.AsAsyncEnumerable().WithCancellation(ct))
        {
            var d=row.doc;documents++;
            if(d.AnalysisState=="failed")analysisFailed++;
            else if(d.AnalysisModel != null && d.AnalysisState is ("sorted" or "review"))interpreted++;
            var item=Item(d,row.organization);
            switch(item.Work)
            {
                case "admin_action": adminAction++;if(attention.Count<5)attention.Add(item);break;
                case "owner_action":ownerAction++;break;
                case "special_review":specialReview++;break;
                case "processing":processing++;break;
            }
        }
        var attempts=interpreted+analysisFailed;
        return new { organizations,agencies,documents,failedDocuments,interpreted,analysisFailed,
            interpretationRate=attempts==0?(decimal?)null:Math.Round(100m*interpreted/attempts,1),
            adminAction,ownerAction,specialReview,processing,attention };
    }

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/documents", async (TaxoraDb db, string? q, int? page, string? state, string? problem, CancellationToken ct) =>
        {
            var term = (q ?? "").Trim().ToLowerInvariant();
            if (term.Length > 100 || state is not (null or "" or "all" or "needs_review" or "reviewed" or "failed" or "processing" or "admin_action" or "owner_action" or "special_review")) return Results.BadRequest();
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
            var rows = from d in query join o in db.Organizations.AsNoTracking() on d.OrganizationId equals o.Id
                orderby d.CreatedAt descending,d.Id select new { doc=d, organization=o.DisplayName };
            if(state is "admin_action" or "owner_action" or "special_review")
            {
                int count=0;var items=new List<WorkItem>();
                var groups = new Dictionary<string,ProblemGroup>(StringComparer.Ordinal);
                await foreach(var row in rows.AsAsyncEnumerable().WithCancellation(ct))
                {
                    var item=Item(row.doc,row.organization);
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
            return Results.Ok(new {items=selected.Select(r=>Item(r.doc,r.organization)),total,page=index});
        });
        group.MapGet("/documents/{id:guid}", async (Guid id,TaxoraDb db,AccountingAnalyzer analyzer,CancellationToken ct) =>
        {
            var row = await (from document in Active(db) join o in db.Organizations.AsNoTracking() on document.OrganizationId equals o.Id
                where document.Id == id select new { doc=document,organization=o.DisplayName }).SingleOrDefaultAsync(ct);
            if (row is null) return Results.NotFound();
            var d = row.doc; var h = Hint(d);
            return Results.Ok(new { d.Id,row.organization,d.FileName,d.ContentType,d.Kind,d.Status,d.Period,d.DocumentDate,
                d.Supplier,d.Currency,d.GrossAmount,d.VatAmount,d.AnalysisState,d.PostingHintState,d.AnalysisModel,
                d.AIInputTokens,d.AIOutputTokens,d.HintInputTokens,d.HintOutputTokens,d.Revision,
                hasPosting=d.PostingJson != null, hint=h, issues=Issues(d,h), work=Route(d,h,Issues(d,h)),
                canRetry=analyzer.Enabled && CanRetry(d,h), canCorrect=CanCorrect(d,h),
                primaryIssue=AdminWorkRouting.PrimaryIssue(Issues(d,h)),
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
            IAntiforgery csrf,AccountingAnalyzer analyzer,CancellationToken ct) =>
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
