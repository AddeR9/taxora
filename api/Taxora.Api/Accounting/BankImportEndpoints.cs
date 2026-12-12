using System.Data;
using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Data;
using Taxora.Application.Banking;
using Taxora.Application.Payments;
using Taxora.Infrastructure.Persistence.Payments;
using Taxora.Infrastructure.Persistence.Banking;
using static Taxora.Api.Accounting.BankTransactionQueries;

namespace Taxora.Api.Accounting;

public static class BankImportEndpoints
{
    public sealed record AccountInput(string? Label, string? Kind, bool Confirmed);
    public sealed record ImportInput(Guid AccountId, DateOnly PeriodStart, DateOnly PeriodEnd, string? Csv, bool Confirmed, string? WorkbookBase64 = null, string? NewAccountKind = null);
    public sealed record WorkbookInput(string? WorkbookBase64);
    private static async Task<(Guid User, Guid Organization)?> Owner(HttpContext http, TaxoraDb db, CancellationToken ct)
    {
        if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var user)) return null;
        var memberships = await db.OrganizationMembers.AsNoTracking().Where(m => m.UserId == user).Take(2).ToListAsync(ct);
        if (memberships.Count != 1 || memberships[0].Role is not ("owner" or "admin")) return null;
        return (user, memberships[0].OrganizationId);
    }
    private static object AccountDto(BankImportAccount a) => new { a.Id, a.Label, a.Kind, identified=a.BankIdentity!=null, currency = "SEK" };
    private static object BatchDto(BankImportBatch b, bool alreadyImported = false) => new {
        b.Id, b.AccountId, b.PeriodStart, b.PeriodEnd, b.RowCount, b.CreatedAt, currency = "SEK", workbookFormat=b.WorkbookFormat, alreadyImported
    };
    private sealed record DocumentMatchView(string State,Guid? DocumentId=null,Guid? DocumentRevision=null,
        Guid? LinkId=null,string? MatchBasis=null,Guid? PaymentId=null,DateOnly? ConfirmedPaymentDate=null);
    public sealed record ReviewInput(Guid TransactionId, int Version, string? Decision, string? Category, decimal? BusinessAmount);
    public sealed record LinkInput(Guid TransactionId,int ReviewVersion,Guid DocumentId,Guid DocumentRevision);
    public sealed record LinkRequest(LinkInput[]? Links,bool Confirmed);
    public sealed record ReleaseInput(Guid LinkId,bool Confirmed);
    public sealed record InstallmentInput(Guid DocumentId,Guid DocumentRevision,BankInstallmentItem[]? Items,bool Confirmed,bool ExplicitSelection=false);
    public sealed record AttachPaymentInput(Guid TransactionId,int ReviewVersion,Guid DocumentId,Guid DocumentRevision,Guid PaymentId,bool Confirmed,DateOnly? ConfirmedPaymentDate = null,bool ExplicitSelection = false);
    public sealed record ReviewRequest(ReviewInput[]? Rows, bool Confirmed);
    public sealed record ManualInput(Guid Id, DateOnly ExpenseDate, string? Merchant, decimal Amount, string? Category, string? Payment, Guid? DocumentId, string? Note, bool Confirmed);
    private static BankReviewInput[]? ReviewRows(ReviewRequest input) =>
        input.Rows?.Select(row => row is null ? null! :
            new BankReviewInput(row.TransactionId, row.Version, row.Decision, row.Category, row.BusinessAmount)).ToArray();

    private static IResult ReviewResult(BankReviewResult result) => result.Error switch
    {
        BankReviewError.None => Results.Ok(new { count = result.Count }),
        BankReviewError.NotFound => Results.NotFound(),
        BankReviewError.ReviewChanged => Results.Conflict(new { code = "review_changed" }),
        BankReviewError.InvalidReview => Results.BadRequest(new { code = "invalid_review" }),
        BankReviewError.InvalidRequest => Results.BadRequest(),
        _ => throw new ArgumentOutOfRangeException(nameof(result))
    };

    private static IResult LinkResult(BankLinkResult result) => result.Error switch
    {
        BankLinkError.None => Results.Ok(new { count = result.Count }),
        BankLinkError.NotFound => Results.NotFound(),
        BankLinkError.LinkChanged => Results.Conflict(new { code = "link_changed" }),
        BankLinkError.IndividualReviewRequired => Results.BadRequest(new { code = "invoice_match_individual_review" }),
        BankLinkError.InvalidRequest => Results.BadRequest(),
        _ => throw new ArgumentOutOfRangeException(nameof(result))
    };

    private static object ReviewDto(BankTransactionReview? r) => new { version = r?.Version ?? 0, decision = r?.Decision ?? "unreviewed", category = r?.Category, businessAmount = r?.BusinessAmount };
    private static object ManualDto(ManualExpenseDraft d) => new {d.Id,d.ExpenseDate,d.Merchant,d.Amount,d.Category,d.Payment,d.DocumentId,d.Note,d.CreatedAt};
    private static bool Retryable(PostgresException e) => e.SqlState is "23505" or "40001" or "40P01";

    private static bool TryMonth(string month,out DateOnly start) =>
        DateOnly.TryParseExact(month+"-01","yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None,out start) && start.Year>=2000 && start.Year<=DateTime.UtcNow.Year;
    internal static async Task<IReadOnlyDictionary<string,BankMerchantSuggestion>> LearnedSuggestions(
        TaxoraDb db,Guid org,CancellationToken ct)
    {
        var evidence=await (from t in OwnedTransactions(db,org)
            join r in db.BankTransactionReviews.AsNoTracking() on t.Id equals r.TransactionId
            where t.Amount<0&&!db.BankTransactionReviews.Any(o=>o.TransactionId==r.TransactionId&&o.Version>r.Version)
            select new {t.Description,r.Decision,r.Category}).Take(20001).ToListAsync(ct);
        // Never learn from a truncated set that could hide contradictory reviews.
        return evidence.Count>20000 ? new Dictionary<string,BankMerchantSuggestion>()
            : BankReviewLearning.Build(evidence.Select(x=>(x.Description,x.Decision,x.Category)));
    }

    private static BankMerchantSuggestion EffectiveSuggestion(BankImportTransaction row, IReadOnlyDictionary<Guid,BankAiSuggestion> cached, IReadOnlyDictionary<string,BankMerchantSuggestion> learned)
        => row.Amount<0 && learned.TryGetValue(BankReviewLearning.Key(row.Description),out var hint) ? hint : cached.TryGetValue(row.Id,out var ai) && row.Amount<0
            ? new(ai.Queue,ai.Category) : BankMerchantRules.Suggest(row.Description,row.Amount);

    public static void MapBankImportEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/bank-import").RequireAuthorization();
        api.MapGet("/accounts", async (HttpContext http, TaxoraDb db, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.StatusCode(403);
            var rows = await db.BankImportAccounts.AsNoTracking().Where(a => a.OrganizationId == owner.Value.Organization)
                .OrderBy(a => a.Label).ToListAsync(ct);
            return Results.Ok(rows.Select(AccountDto));
        });
        api.MapPost("/accounts", async (AccountInput input, HttpContext http, TaxoraDb db, IAntiforgery csrf, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.StatusCode(403);
            if (!await csrf.IsRequestValidAsync(http) || !input.Confirmed) return Results.BadRequest();
            var label = input.Label?.Trim();
            if (label is not { Length: > 0 and <= 80 } || label.Any(char.IsControl) ||
                input.Kind is not ("business" or "private" or "mixed")) return Results.BadRequest();
            var normalized = label.ToUpperInvariant();
            if (normalized.Length > 80) return Results.BadRequest();
            var account = new BankImportAccount { OrganizationId = owner.Value.Organization, CreatedByUserId = owner.Value.User,
                Label = label, NormalizedLabel = normalized, Kind = input.Kind };
            db.BankImportAccounts.Add(account);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: "23505" })
            { return Results.Conflict(new { code = "account_label_exists" }); }
            return Results.Ok(AccountDto(account));
        }).RequireRateLimiting("profile-update");

        api.MapGet("/accounts/{accountId:guid}/batches", async (Guid accountId, HttpContext http, TaxoraDb db, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.StatusCode(403);
            if (!await db.BankImportAccounts.AnyAsync(a => a.Id == accountId && a.OrganizationId == owner.Value.Organization, ct))
                return Results.NotFound();
            var batches = await db.BankImportBatches.AsNoTracking().Where(b => b.AccountId == accountId)
                .OrderByDescending(b => b.PeriodEnd).ToListAsync(ct);
            return Results.Ok(batches.Select(b => BatchDto(b)));
        });
        api.MapPost("/inspect-workbook", async (WorkbookInput input, HttpContext http, TaxoraDb db, IAntiforgery csrf, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var owner=await Owner(http,db,ct);
            if (owner is null) return Results.StatusCode(403);
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest();
            var bytes=BankWorkbookImport.Decode(input.WorkbookBase64);
            if(bytes is null) return Results.BadRequest(new {code="bank_file_size"});
            var result=BankWorkbookImport.Read(bytes,DateOnly.FromDateTime(DateTime.UtcNow));
            if(result.Error is not null) return Results.BadRequest(new {code=result.Error});
            var identity=result.AccountReference is string reference ? BankWorkbookImport.AccountIdentity(owner.Value.Organization,reference):null;
            var account=identity is null?null:await db.BankImportAccounts.AsNoTracking().SingleOrDefaultAsync(a=>a.OrganizationId==owner.Value.Organization&&a.BankIdentity==identity,ct);
            return Results.Ok(new {format=result.Format,periodStart=result.Start,periodEnd=result.End,rowCount=result.Count,
                accountId=account?.Id,accountLabel=account?.Label,accountSuffix=result.AccountReference is string number?number[^4..]:null});
        }).RequireRateLimiting("profile-update").WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(4_000_000));

        api.MapPost("/batches", async (ImportInput input, HttpContext http, TaxoraDb db, IAntiforgery csrf, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.StatusCode(403);
            if (!await csrf.IsRequestValidAsync(http) || !input.Confirmed) return Results.BadRequest();
            if(input.NewAccountKind is not (null or "business" or "private" or "mixed")) return Results.BadRequest();
            var today=DateOnly.FromDateTime(DateTime.UtcNow);
            byte[]? workbook=null;
            string? workbookFormat=null;
            string? reference=null;
            string? csv=input.Csv;
            if(input.WorkbookBase64 is not null)
            {
                if(input.Csv is not null) return Results.BadRequest(new {code="invalid_file"});
                workbook=BankWorkbookImport.Decode(input.WorkbookBase64);
                if(workbook is null) return Results.BadRequest(new {code="bank_file_size"});
                var result=BankWorkbookImport.Read(workbook,today);
                if(result.Error is not null) return Results.BadRequest(new {code=result.Error});
                if(result.Start!=input.PeriodStart || result.End!=input.PeriodEnd) return Results.BadRequest(new {code="invalid_bank_period"});
                csv=result.Csv;workbookFormat=result.Format;reference=result.AccountReference;
            }
            var parsed = BankCsvImport.Parse(csv, input.PeriodStart, input.PeriodEnd, today);
            if (parsed.Error is not null) return Results.BadRequest(new { code = parsed.Error });
            try
            {
                // Serializable read/write prevents two simultaneous overlapping imports from both committing.
                await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                var org=owner.Value.Organization;
                var identity=reference is null?null:BankWorkbookImport.AccountIdentity(org,reference);
                var matched=identity is null?null:await db.BankImportAccounts.SingleOrDefaultAsync(a=>a.OrganizationId==org&&a.BankIdentity==identity,ct);
                BankImportAccount? account=null;
                if(input.AccountId!=Guid.Empty)
                {
                    account=await db.BankImportAccounts.SingleOrDefaultAsync(a=>a.Id==input.AccountId&&a.OrganizationId==org,ct);
                    if(account is null)return Results.NotFound();
                    if(identity is not null && ((matched is not null && matched.Id!=account.Id) ||
                       (account.BankIdentity is not null && account.BankIdentity!=identity)))
                        return Results.Conflict(new {code="bank_account_mismatch"});
                    // A legacy account may only be bound after checking all existing native originals.
                    if(identity is not null && account.BankIdentity is null)
                    {
                        var originals=await db.BankImportBatches.AsNoTracking().Where(b=>b.AccountId==account.Id&&b.OriginalWorkbook!=null).Select(b=>b.OriginalWorkbook!).ToListAsync(ct);
                        foreach(var original in originals)
                        {
                            var prior=BankWorkbookImport.Read(original,today);
                            if(prior.Error is not null || prior.AccountReference!=reference)
                                return Results.Conflict(new {code="bank_account_mismatch"});
                        }
                        account.BankIdentity=identity;
                    }
                }
                else if(matched is not null) account=matched;
                else
                {
                    if(input.NewAccountKind is null)return Results.BadRequest(new {code="bank_account_required"});
                    // Avoid duplicating an existing legacy CSV/native import under a new account.
                    if(await (from b in db.BankImportBatches join a in db.BankImportAccounts on b.AccountId equals a.Id
                        where a.OrganizationId==org && a.BankIdentity==null && b.Fingerprint==parsed.Fingerprint select b.Id).AnyAsync(ct))
                        return Results.Conflict(new {code="bank_existing_account"});
                    var prefix=reference is not null?"Skandia •••• "+reference[^4..]:input.NewAccountKind=="business"?"Företagskonto":input.NewAccountKind=="mixed"?"Blandat konto":"Privat konto";
                    var id=Guid.NewGuid();
                    var label=prefix+" · "+id.ToString("N")[..6];
                    account=new BankImportAccount {Id=id,OrganizationId=org,CreatedByUserId=owner.Value.User,Kind=input.NewAccountKind,
                        Label=label,NormalizedLabel=label.ToUpperInvariant(),BankIdentity=identity};
                    db.BankImportAccounts.Add(account);
                }
                var existing = await db.BankImportBatches.AsNoTracking().FirstOrDefaultAsync(b =>
                    b.AccountId == account.Id && b.Fingerprint == parsed.Fingerprint, ct);
                if (existing is not null)
                {
                    // Persist an explicit legacy identity binding even for duplicate content.
                    await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
                    return Results.Ok(BatchDto(existing,true));
                }
                if (await db.BankImportBatches.AnyAsync(b => b.AccountId == account.Id &&
                    b.PeriodStart <= input.PeriodEnd && b.PeriodEnd >= input.PeriodStart, ct))
                    return Results.Conflict(new { code = "overlapping_period_review" });
                var batch = new BankImportBatch { AccountId = account.Id, PeriodStart = input.PeriodStart,
                    PeriodEnd = input.PeriodEnd, Fingerprint = parsed.Fingerprint!, OriginalCsv = csv!, OriginalWorkbook=workbook, WorkbookFormat=workbookFormat,
                    RowCount = parsed.Rows.Count, CreatedByUserId = owner.Value.User };
                db.BankImportBatches.Add(batch);
                db.BankImportTransactions.AddRange(parsed.Rows.Select((r, i) => new BankImportTransaction {
                    BatchId = batch.Id, RowNumber = i + 1, BookingDate = r.BookingDate, Description = r.Description, Amount = r.Amount
                }));
                await db.SaveChangesAsync(ct);
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO "BankAiJobs" ("BatchId","State","UpdatedAt") VALUES ({batch.Id},'queued',now())
                    ON CONFLICT ("BatchId") DO NOTHING
                    """,ct);
                await tx.CommitAsync(ct);
                return Results.Ok(BatchDto(batch));
            }
            catch (PostgresException e) when (Retryable(e))
            { return Results.Conflict(new { code = "import_conflict_retry" }); }
            catch (DbUpdateException e) when (e.InnerException is PostgresException pg && Retryable(pg))
            { return Results.Conflict(new { code = "import_conflict_retry" }); }
        }).RequireRateLimiting("profile-update").WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(8_000_000));

        api.MapGet("/batches/{batchId:guid}/original", async (Guid batchId,HttpContext http,TaxoraDb db,CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl="no-store";
            var owner=await Owner(http,db,ct);
            if(owner is null)return Results.StatusCode(403);
            var batch=await (from b in db.BankImportBatches.AsNoTracking() join a in db.BankImportAccounts on b.AccountId equals a.Id
                where b.Id==batchId && a.OrganizationId==owner.Value.Organization select b).SingleOrDefaultAsync(ct);
            if(batch is null)return Results.NotFound();
            if(batch.OriginalWorkbook is byte[] bytes)
            {
                var xlsx=BankWorkbookImport.IsXlsx(bytes);
                return Results.File(bytes,xlsx?"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet":"application/vnd.ms-excel",xlsx?"kontoutdrag.xlsx":"kontoutdrag.xls");
            }
            return Results.File(System.Text.Encoding.UTF8.GetBytes(batch.OriginalCsv),"text/csv","kontoutdrag.csv");
        });

        // Explicit bounded analysis; no paid calls from GET or import transactions.
        api.MapPost("/batches/{batchId:guid}/analyze", async (Guid batchId,HttpContext http,TaxoraDb db,IAntiforgery csrf,IBankTransactionAnalyzer analyzer,CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl="no-store";
            var owner=await Owner(http,db,ct);
            if(owner is null)return Results.StatusCode(403);
            if(!await csrf.IsRequestValidAsync(http))return Results.BadRequest();
            if(!await (from b in db.BankImportBatches join a in db.BankImportAccounts on b.AccountId equals a.Id
                where b.Id==batchId&&a.OrganizationId==owner.Value.Organization select b.Id).AnyAsync(ct))return Results.NotFound();
            if(!analyzer.Enabled)return Results.Conflict(new {code="bank_ai_disabled"});
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "BankAiJobs" ("BatchId","State","UpdatedAt") VALUES ({batchId},'queued',now())
                ON CONFLICT ("BatchId") DO UPDATE SET "State"='queued',"UpdatedAt"=now()
                WHERE "BankAiJobs"."State"='failed'
                """,ct);
            return Results.Accepted();
        }).RequireRateLimiting("bank-review");

        api.MapGet("/batches/{batchId:guid}/transactions", async (Guid batchId, HttpContext http, TaxoraDb db, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.StatusCode(403);
            var authorized = await (from b in db.BankImportBatches join a in db.BankImportAccounts on b.AccountId equals a.Id
                where b.Id == batchId && a.OrganizationId == owner.Value.Organization select b.Id).AnyAsync(ct);
            if (!authorized) return Results.NotFound();
            var rows = await db.BankImportTransactions.AsNoTracking().Where(r => r.BatchId == batchId)
                .OrderBy(r => r.RowNumber).ToListAsync(ct);
            var latest = await db.BankTransactionReviews.AsNoTracking().Where(r => db.BankImportTransactions.Any(t => t.Id == r.TransactionId && t.BatchId == batchId))
                .Where(r => !db.BankTransactionReviews.Any(other => other.TransactionId == r.TransactionId && other.Version > r.Version)).ToDictionaryAsync(r => r.TransactionId, ct);
            var learned=await LearnedSuggestions(db,owner.Value.Organization,ct);
            var cached=await db.BankAiSuggestions.AsNoTracking().Where(s=>db.BankImportTransactions.Any(t=>t.Id==s.TransactionId&&t.BatchId==batchId)).ToDictionaryAsync(s=>s.TransactionId,ct);
            return Results.Ok(rows.Select(r => new { r.Id, r.RowNumber, r.BookingDate, r.Description, r.Amount,
                currency = "SEK", suggestion = EffectiveSuggestion(r,cached,learned), review = ReviewDto(latest.GetValueOrDefault(r.Id)) }));
        });

        api.MapPut("/batches/{batchId:guid}/reviews", async (Guid batchId, ReviewRequest input,
            HttpContext http, TaxoraDb db, IAntiforgery csrf, SaveBankReviews saveReviews, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.StatusCode(403);
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest();

            var result = await saveReviews.ExecuteAsync(owner.Value.Organization, owner.Value.User,
                new BankReviewScope.Batch(batchId), input.Confirmed, ReviewRows(input), ct);
            return ReviewResult(result);
        }).RequireRateLimiting("bank-review");

        // Bank payments are deliberately separate from document outlays until reconciliation.
        api.MapGet("/analysis/{month}",async (string month,HttpContext http,TaxoraDb db,IConfiguration config,IBankTransactionAnalyzer analyzer,CancellationToken ct)=>
        {
            http.Response.Headers.CacheControl="no-store";
            var owner=await Owner(http,db,ct);
            if(owner is null)return Results.StatusCode(403);
            if(!TryMonth(month,out var start))return Results.BadRequest();
            var end=start.AddMonths(1);
            var org=owner.Value.Organization;
            var states=await db.Database.SqlQueryRaw<string>("""
                SELECT COALESCE(j."State",'not_started') AS "Value"
                FROM "BankImportBatches" b JOIN "BankImportAccounts" a ON a."Id"=b."AccountId"
                LEFT JOIN "BankAiJobs" j ON j."BatchId"=b."Id"
                WHERE a."OrganizationId"={0} AND b."PeriodStart"<{1} AND b."PeriodEnd">={2}
                """,org,end,start).ToListAsync(ct);
            var enabled=analyzer.Enabled&&config.GetValue<bool>("AccountingAI:BankBackgroundEnabled");
            var state=!enabled?"disabled":states.Any(s=>s=="processing"||s=="queued")?"processing":
                states.Contains("failed")?"failed":states.Contains("not_started")?"not_started":states.Count>0?"done":"none";
            return Results.Ok(new {state});
        });

        api.MapGet("/cost-months", async (HttpContext http, TaxoraDb db, BankCostOverview overview, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.StatusCode(403);
            return Results.Ok(await overview.ExecuteAsync(owner.Value.Organization, ct));
        });
        api.MapGet("/costs/{month}",async (string month,bool? forDocuments,HttpContext http,TaxoraDb db,EfBankMatchSource matchSource,IConfiguration config,CancellationToken ct)=>
        {
            http.Response.Headers.CacheControl="no-store";
            var owner=await Owner(http,db,ct);
            if(owner is null)return Results.StatusCode(403);
            if(!TryMonth(month,out var start))return Results.BadRequest();
            var end=start.AddMonths(1);
            // The same server candidate and reservation logic drives both views.
            // Document view includes cross-month confirmed links regardless of date.
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
            Guid[]? documentIds=null;
            Guid[] linkedTransactions=[];
            if(forDocuments==true)
            {
                var docs=await db.AccountingDocuments.AsNoTracking().Where(d=>d.OrganizationId==owner.Value.Organization&&
                    d.ExcludedAt==null&&d.Period==start&&d.IncomeStatementJson==null)
                    .Select(d=>new {d.Id,d.DocumentDate}).Take(5001).ToListAsync(ct);
                if(docs.Count>5000)return Results.BadRequest(new {code="bank_month_limit"});
                documentIds=docs.Select(d=>d.Id).ToArray();
                if(documentIds.Length==0)return Results.Ok(new {available=true,rows=Array.Empty<object>()});
                var dates=docs.Where(d=>d.DocumentDate.HasValue).Select(d=>d.DocumentDate!.Value).Append(start).ToArray();
                start=dates.Min().AddDays(-BankDocumentMatching.WindowDays);
                end=dates.Max().AddDays(BankDocumentMatching.MaximumInvoiceDueLagDays+
                    BankDocumentMatching.MaximumKnownMerchantLateDays+BankDocumentMatching.WindowDays+1);
                // A manually misplaced very old document must not cause an unbounded scan.
                if(end.DayNumber-start.DayNumber>370)return Results.Ok(new {available=false,rows=Array.Empty<object>()});
                linkedTransactions=await db.BankDocumentLinks.AsNoTracking().Where(l=>documentIds.Contains(l.DocumentId)&&l.ReleasedAt==null)
                    .Select(l=>l.TransactionId).Take(5001).ToArrayAsync(ct);
                if(linkedTransactions.Length>5000)return Results.BadRequest(new {code="bank_month_limit"});
            }
            var cap=forDocuments==true?10000:5000;
            var rows=await OwnedTransactions(db,owner.Value.Organization).Where(t=>t.Amount<0&&
                    ((t.BookingDate>=start&&t.BookingDate<end)||linkedTransactions.Contains(t.Id)))
                .OrderBy(t=>t.BookingDate).ThenBy(t=>t.Id).Take(cap+1).ToListAsync(ct);
            if(rows.Count>cap)return Results.BadRequest(new {code="bank_month_limit"});
            var ids=rows.Select(t=>t.Id).ToArray();
            var batchIds=rows.Select(t=>t.BatchId).Distinct().ToArray();
            var formats=await (from b in db.BankImportBatches.AsNoTracking()
                join a in db.BankImportAccounts.AsNoTracking() on b.AccountId equals a.Id
                where a.OrganizationId==owner.Value.Organization && batchIds.Contains(b.Id)
                select new {b.Id,b.WorkbookFormat}).ToDictionaryAsync(b=>b.Id,b=>b.WorkbookFormat,ct);
            var latest=await db.BankTransactionReviews.AsNoTracking().Where(r=>ids.Contains(r.TransactionId))
                .Where(r=>!db.BankTransactionReviews.Any(o=>o.TransactionId==r.TransactionId&&o.Version>r.Version)).ToDictionaryAsync(r=>r.TransactionId,ct);
            var learned=await LearnedSuggestions(db,owner.Value.Organization,ct);
            var cached=await db.BankAiSuggestions.AsNoTracking().Where(s=>ids.Contains(s.TransactionId)).ToDictionaryAsync(s=>s.TransactionId,ct);
            var candidates=await matchSource.ReadAsync(owner.Value.Organization,start,end,ct,
                AccountingDocumentEndpoints.PaymentPreviewEnabled(config,owner.Value.Organization));
            var (matches,revisions,matchAvailable)=candidates;
            var active=await db.BankDocumentLinks.AsNoTracking().Where(l=>ids.Contains(l.TransactionId)&&l.ReleasedAt==null).ToDictionaryAsync(l=>l.TransactionId,ct);
            var linkedIds=active.Values.Select(l=>l.DocumentId).Concat(matches.Values.Where(m=>m.DocumentId.HasValue).Select(m=>m.DocumentId!.Value)).Distinct().ToArray();
            var reservations=await db.BankDocumentLinks.AsNoTracking().Where(l=>l.ReleasedAt==null&&linkedIds.Contains(l.DocumentId))
                .Select(l=>new {l.DocumentId,l.SupplementalPaymentId}).ToListAsync(ct);
            var reservedSet=reservations.Select(l=>l.DocumentId).ToHashSet();
            var legacyReserved=reservations.Where(l=>l.SupplementalPaymentId==null).Select(l=>l.DocumentId).ToHashSet();
            var paymentReserved=reservations.Where(l=>l.SupplementalPaymentId!=null).Select(l=>l.SupplementalPaymentId!.Value).ToHashSet();
            var docState=await db.AccountingDocuments.AsNoTracking().Where(d=>d.OrganizationId==owner.Value.Organization&&linkedIds.Contains(d.Id)&&d.ExcludedAt==null&&d.IncomeStatementJson==null&&(d.AnalysisState=="sorted"||d.AnalysisState=="manual"||d.AnalysisState=="review"))
                .Select(d=>new {d.Id,d.Revision}).ToDictionaryAsync(d=>d.Id,d=>d.Revision,ct);
            DocumentMatchView MatchDto(BankImportTransaction row)
            {
                if(active.TryGetValue(row.Id,out var link))
                {
                    var r=latest.GetValueOrDefault(row.Id);
                    var valid=r!=null&&(r.Decision=="business"||r.Decision=="mixed")&&r.Version==link.ReviewVersion&&docState.TryGetValue(link.DocumentId,out var rev)&&rev==link.DocumentRevision;
                    if(link.SupplementalPaymentId is Guid existingPayment)
                        return new(valid?"linked":"stale",link.DocumentId,link.DocumentRevision,link.Id,PaymentId:existingPayment);
                    return new(valid?"linked":"stale",link.DocumentId,link.DocumentRevision,link.Id);
                }
                var hint=matches.GetValueOrDefault(row.Id)??new BankMatchHint(matchAvailable?"none":"unavailable");
                var id=hint.DocumentId;
                if (hint.MatchBasis=="manual_payment" && id is Guid docId && candidates.SupplementalPayments.TryGetValue(row.Id,out var paymentId))
                {
                    if(legacyReserved.Contains(docId)||paymentReserved.Contains(paymentId))
                        return new("reserved");
                    var r=latest.GetValueOrDefault(row.Id);
                    if(r!=null && r.Decision!="unreviewed" && (r.Decision!="business" || r.BusinessAmount!=-row.Amount))
                        return new("none");
                    return new(hint.State,id,revisions[docId],MatchBasis:hint.MatchBasis,PaymentId:paymentId,
                        ConfirmedPaymentDate:candidates.SupplementalPaymentDates[row.Id]);
                }
                if(id.HasValue&&reservedSet.Contains(id.Value))return new("reserved");
                return new(hint.State,id,id.HasValue&&revisions.TryGetValue(id.Value,out var revision)?(Guid?)revision:null,MatchBasis:hint.MatchBasis);
            }
            var targetIds=documentIds?.ToHashSet();
            var view=rows.Select(r=>(Row:r,Match:MatchDto(r)))
                .Where(x=>targetIds==null || (x.Match.DocumentId is Guid id&&targetIds.Contains(id)&&
                    (x.Match.State is "linked" or "stale" ||
                     (x.Match.State=="suggested" && (latest.GetValueOrDefault(x.Row.Id)?.Decision is null or "unreviewed" or "business" or "mixed")))))
                .Select(x=>new {x.Row.Id,x.Row.RowNumber,x.Row.BookingDate,x.Row.Description,x.Row.Amount,currency="SEK",
                    bankSource=formats.GetValueOrDefault(x.Row.BatchId)=="skandia-v1"?"skandia":"unknown",
                    suggestion=EffectiveSuggestion(x.Row,cached,learned),review=ReviewDto(latest.GetValueOrDefault(x.Row.Id)),
                    documentMatch=x.Match}).ToArray();
            await tx.CommitAsync(ct);
            if(forDocuments==true)return Results.Ok(new {available=matchAvailable,rows=view});
            return Results.Ok(view);
        });
        api.MapPut("/costs/{month}/reviews", async (string month, ReviewRequest input,
            HttpContext http, TaxoraDb db, IAntiforgery csrf, SaveBankReviews saveReviews, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.StatusCode(403);
            if (!TryMonth(month, out var start) || !await csrf.IsRequestValidAsync(http)) return Results.BadRequest();

            var result = await saveReviews.ExecuteAsync(owner.Value.Organization, owner.Value.User,
                new BankReviewScope.Month(start), input.Confirmed, ReviewRows(input), ct);
            return ReviewResult(result);
        }).RequireRateLimiting("bank-review");

        // Explicit confirmation, not a heuristic posting.
        api.MapPut("/costs/{month}/links", async (string month, LinkRequest input, HttpContext http,
            TaxoraDb db, IAntiforgery csrf, ConfirmBankDocumentLinks confirmLinks, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.StatusCode(403);
            if (!TryMonth(month, out var start) || !await csrf.IsRequestValidAsync(http)) return Results.BadRequest();

            var links = input.Links?.Select(link => link is null ? null! :
                new BankLinkInput(link.TransactionId, link.ReviewVersion, link.DocumentId, link.DocumentRevision)).ToArray();
            return LinkResult(await confirmLinks.ExecuteAsync(owner.Value.Organization, owner.Value.User,
                start, input.Confirmed, links, ct));
        }).RequireRateLimiting("bank-review");

        api.MapGet("/links/manual-payment-candidates/{transactionId:guid}",async (Guid transactionId,int reviewVersion,
            HttpContext http,TaxoraDb db,IConfiguration config,CancellationToken ct)=>
        {
            http.Response.Headers.CacheControl="no-store";
            var owner=await Owner(http,db,ct);
            if(owner is null) return Results.Forbid();
            if(!AccountingDocumentEndpoints.PaymentPreviewEnabled(config,owner.Value.Organization)) return Results.NotFound();
            if(!await db.OrganizationMembers.AnyAsync(m=>m.OrganizationId==owner.Value.Organization &&
                m.UserId==owner.Value.User && m.Role=="owner",ct)) return Results.Forbid();
            var today=DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow,"Europe/Stockholm").DateTime);
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
            var choices=await new EfManualBankPaymentSource(db).ReadAsync(owner.Value.Organization,transactionId,reviewVersion,today,ct);
            await tx.CommitAsync(ct);
            return Results.Ok(choices);
        });
        api.MapPut("/links/attach-payment", async (AttachPaymentInput input,HttpContext http,TaxoraDb db,
            DbContextOptions<TaxoraDb> options,IConfiguration config,IAntiforgery csrf,CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var owner = await Owner(http,db,ct);
            if (owner is null) return Results.StatusCode(403);
            if (!AccountingDocumentEndpoints.PaymentPreviewEnabled(config,owner.Value.Organization)) return Results.NotFound();
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest();
            var useCase = new AttachBankPaymentEvidence(new EfBankPaymentEvidenceStore(options),TimeProvider.System);
            var result = await useCase.ExecuteAsync(new(owner.Value.Organization,owner.Value.User,input.TransactionId,
                input.ReviewVersion,input.DocumentId,input.DocumentRevision,input.PaymentId,Guid.NewGuid(),input.Confirmed,input.ConfirmedPaymentDate,input.ExplicitSelection),ct);
            return result switch
            {
                AttachBankEvidenceError.None => Results.Ok(new {count=1}),
                AttachBankEvidenceError.NotAuthorized => Results.Forbid(),
                AttachBankEvidenceError.NotFound => Results.NotFound(),
                AttachBankEvidenceError.InvalidRequest => Results.BadRequest(),
                _ => Results.Conflict(new {code="link_changed"})
            };
        }).RequireRateLimiting("bank-review");

        api.MapGet("/costs/{month}/installments",async (string month,bool? manual,HttpContext http,TaxoraDb db,IConfiguration config,CancellationToken ct)=>
        {
            http.Response.Headers.CacheControl="no-store";
            var owner=await Owner(http,db,ct);
            if(owner is null) return Results.Forbid();
            if(!TryMonth(month,out var start)) return Results.BadRequest();
            if(!AccountingDocumentEndpoints.PaymentPreviewEnabled(config,owner.Value.Organization) ||
                !await db.OrganizationMembers.AnyAsync(m=>m.OrganizationId==owner.Value.Organization &&
                    m.UserId==owner.Value.User && m.Role=="owner",ct)) return Results.Ok(new BankInstallmentSuggestions(false,[]));
            var today=DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow,"Europe/Stockholm").DateTime);
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
            var found=await new EfBankInstallmentSource(db).ReadAsync(owner.Value.Organization,today,ct,manual==true);
            var end=start.AddMonths(1);
            await tx.CommitAsync(ct);
            return Results.Ok(found with {Groups=found.Groups.Where(g=>g.Rows.Any(r=>r.BookingDate>=start && r.BookingDate<end)).ToArray()});
        });
        api.MapPut("/links/confirm-installments",async (InstallmentInput input,HttpContext http,TaxoraDb db,
            DbContextOptions<TaxoraDb> options,IConfiguration config,IAntiforgery csrf,CancellationToken ct)=>
        {
            http.Response.Headers.CacheControl="no-store";
            var owner=await Owner(http,db,ct);
            if(owner is null) return Results.Forbid();
            if(!AccountingDocumentEndpoints.PaymentPreviewEnabled(config,owner.Value.Organization)) return Results.NotFound();
            if(!await csrf.IsRequestValidAsync(http) || input.Items is null) return Results.BadRequest();
            var useCase=new ConfirmBankInstallments(new EfBankInstallmentStore(options),TimeProvider.System);
            var result=await useCase.ExecuteAsync(new(owner.Value.Organization,owner.Value.User,input.DocumentId,
                input.DocumentRevision,input.Items,input.Confirmed,input.ExplicitSelection),ct);
            return result switch
            {
                ManualPaymentError.None => Results.Ok(new {count=input.Items.Length}),
                ManualPaymentError.NotAuthorized => Results.Forbid(),
                ManualPaymentError.InvalidRequest => Results.BadRequest(),
                _ => Results.Conflict(new {code="link_changed"})
            };
        }).RequireRateLimiting("bank-review");

        api.MapPut("/links/release", async (ReleaseInput input, HttpContext http, TaxoraDb db,
            IAntiforgery csrf, ReleaseBankDocumentLink releaseLink, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.StatusCode(403);
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest();
            return LinkResult(await releaseLink.ExecuteAsync(owner.Value.Organization, owner.Value.User,
                input.LinkId, input.Confirmed, ct));
        }).RequireRateLimiting("bank-review");

        api.MapGet("/manual-expenses", async (HttpContext http, TaxoraDb db, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl="no-store";
            var owner=await Owner(http,db,ct);
            if(owner is null)return Results.StatusCode(403);
            var drafts=await db.ManualExpenseDrafts.AsNoTracking().Where(d=>d.OrganizationId==owner.Value.Organization)
                .OrderByDescending(d=>d.ExpenseDate).ThenByDescending(d=>d.CreatedAt).Take(200).ToListAsync(ct);
            return Results.Ok(drafts.Select(ManualDto));
        });
        api.MapPost("/manual-expenses", async (ManualInput input,HttpContext http,TaxoraDb db,IAntiforgery csrf,CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl="no-store";
            var owner=await Owner(http,db,ct);
            if(owner is null)return Results.StatusCode(403);
            if(!await csrf.IsRequestValidAsync(http)||!input.Confirmed)return Results.BadRequest();
            var merchant=input.Merchant?.Trim();var note=string.IsNullOrWhiteSpace(input.Note)?null:input.Note.Trim();
            if(input.Id==Guid.Empty||input.ExpenseDate.Year<2000||input.ExpenseDate>DateOnly.FromDateTime(DateTime.UtcNow)||
                merchant is not {Length:>0 and <=160}||merchant.Any(char.IsControl)||note is {Length:>500}||note?.Any(char.IsControl)==true||
                !BankReviewRules.Money(input.Amount)||input.Amount<=0||!BankReviewRules.IsCategory(input.Category)||
                input.Payment is not ("business" or "private" or "cash"))return Results.BadRequest();
            if(input.DocumentId is Guid documentId && !await db.AccountingDocuments.AnyAsync(d=>d.Id==documentId &&
                d.OrganizationId==owner.Value.Organization && d.ExcludedAt==null && (d.Kind=="receipt"||d.Kind=="invoice") &&
                d.IncomeStatementJson==null && d.AnalysisState!="income_review" && d.AnalysisState!="manual_akarnet",ct))return Results.NotFound();
            var existing=await db.ManualExpenseDrafts.AsNoTracking().FirstOrDefaultAsync(d=>d.Id==input.Id && d.OrganizationId==owner.Value.Organization,ct);
            if(existing is not null)
                return existing.ExpenseDate==input.ExpenseDate && existing.Merchant==merchant && existing.Amount==input.Amount &&
                    existing.Category==input.Category && existing.Payment==input.Payment && existing.DocumentId==input.DocumentId && existing.Note==note
                    ? Results.Ok(ManualDto(existing)):Results.Conflict(new {code="draft_changed"});
            var draft=new ManualExpenseDraft {Id=input.Id,OrganizationId=owner.Value.Organization,ExpenseDate=input.ExpenseDate,Merchant=merchant,
                Amount=input.Amount,Category=input.Category!,Payment=input.Payment,DocumentId=input.DocumentId,Note=note,CreatedByUserId=owner.Value.User};
            db.ManualExpenseDrafts.Add(draft);
            try{await db.SaveChangesAsync(ct);}
            catch(DbUpdateException e) when(e.InnerException is PostgresException pg && Retryable(pg)){return Results.Conflict(new {code="draft_changed"});}
            return Results.Ok(ManualDto(draft));
        }).RequireRateLimiting("bank-review");
    }
}
