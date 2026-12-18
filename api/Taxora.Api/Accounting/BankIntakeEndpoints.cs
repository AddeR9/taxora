using System.Data;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Data;
using Taxora.Api.Admin;
using Taxora.Api.Notifications;

namespace Taxora.Api.Accounting;

// Original bytes remain tenant-bound. Only a structural digest and column
// indices/formats enter the globally approved registry. Direct original AI analysis
// is explicitly opt-in and separate from publishing.
public static class BankIntakeEndpoints
{
    private static readonly JsonSerializerOptions JsonOptions=new(JsonSerializerDefaults.Web);
    public sealed class CaseRow
    {
        public Guid Id {get;set;}
        public Guid OrganizationId {get;set;}
        public Guid UploadedBy {get;set;}
        public string FileName {get;set;}="";
        public string Extension {get;set;}="";
        public string Sha256 {get;set;}="";
        public byte[] Original {get;set;}=[];
        public Guid Revision {get;set;}
        public DateTimeOffset CreatedAt {get;set;}
        public Guid? BatchId {get;set;}
        public DateTimeOffset? ResolvedAt {get;set;}
    }
    public sealed class CaseSummary
    {
        public Guid Id {get;set;}
        public string FileName {get;set;}="";
        public string Extension {get;set;}="";
        public Guid Revision {get;set;}
        public DateTimeOffset CreatedAt {get;set;}
        public DateTimeOffset? ResolvedAt {get;set;}
    }
    public sealed class AdminSummary : CaseSummaryBase
    {
        public string Organization {get;set;}="";
    }
    public class CaseSummaryBase
    {
        public Guid Id {get;set;}
        public string FileName {get;set;}="";
        public DateTimeOffset CreatedAt {get;set;}
    }
    public sealed class FormatRow
    {
        public string Signature {get;set;}="";
        public int Version {get;set;}
        public string MappingJson {get;set;}="";
        public string? InstituteHint {get;set;}
        public bool Enabled {get;set;}
        public DateTimeOffset CreatedAt {get;set;}
    }
    public sealed record PreviewInput(Guid Revision,BankTableMapping? Mapping,string? Signature=null,string? InstituteHint=null);
    public sealed record AnalysisTurn(string? Question,string? Answer);
    public sealed record AnalysisInput(Guid Revision,string? Question,string? Signature=null,BankTableMapping? Mapping=null,AnalysisTurn[]? History=null,string? Continuation=null);
    public sealed record WithdrawInput(Guid Revision);
    public sealed record ResolveInput(Guid Revision,BankTableMapping? Mapping,Guid AccountId,int ExpectedVersion,
        string? PreviewHash,string? Reason,bool Confirmed,bool BindAccount=false,string? InstituteHint=null,string? Signature=null);
    public sealed record FormatInput(int ExpectedVersion,int? RestoreVersion);
    internal static bool Enabled(HttpContext http)=>http.RequestServices.GetRequiredService<IConfiguration>().GetValue<bool>("BankIntake:Enabled")&&
        AdminSession.Enabled(http.RequestServices.GetRequiredService<IConfiguration>(),http.RequestServices.GetRequiredService<IWebHostEnvironment>());
    internal static bool BlindTest(IConfiguration config)=>config.GetValue<bool>("AccountingAI:DocumentIntelligenceBlindTestEnabled");
    internal static bool AiFirst(IConfiguration config)=>config.GetValue<bool>("AccountingAI:DocumentIntelligenceEnabled");
    private static IResult BlindWriteBlocked()=>Results.Conflict(new{message="Blindtest pågår. Import och gemensam bankkunskap är pausade."});
    private static DateOnly Today()=>DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow,"Europe/Stockholm").DateTime);
    private static Guid? Actor(HttpContext http)=>Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier),out var id)?id:null;
    private static async Task<Guid?> Organization(TaxoraDb db,Guid user,CancellationToken ct)
    {
        var memberships=await db.OrganizationMembers.AsNoTracking().Where(m=>m.UserId==user).Take(2).ToListAsync(ct);
        return memberships.Count==1 && memberships[0].Role is ("owner" or "admin")?memberships[0].OrganizationId:null;
    }
    private static Task<CaseRow?> Case(TaxoraDb db,Guid id,CancellationToken ct)=>db.Database.SqlQuery<CaseRow>($"""
        SELECT "Id","OrganizationId","UploadedBy","FileName","Extension","Sha256","Original","Revision","CreatedAt","BatchId","ResolvedAt"
        FROM "BankIntakeCases" WHERE "Id"={id} AND "WithdrawnAt" IS NULL
        """).SingleOrDefaultAsync(ct);
    private static Task<FormatRow?> Latest(TaxoraDb db,string signature,CancellationToken ct)=>db.Database.SqlQuery<FormatRow>($"""
        SELECT "Signature","Version","MappingJson","Enabled","CreatedAt","InstituteHint" FROM "BankImportFormatVersions"
        WHERE "Signature"={signature} ORDER BY "Version" DESC LIMIT 1
        """).SingleOrDefaultAsync(ct);
    // A structural signature selects a reader candidate. A registry signature
    // additionally scopes approval to the reviewed institute.
    internal static BankTable RegistryTable(BankTable table,string? institute)
        =>institute is null?table:table with {Signature=Hash(Encoding.UTF8.GetBytes("bank-format-v2|"+institute+"|"+table.Signature))};
    private static async Task<(BankTable Table,FormatRow? Version)> FindFormat(TaxoraDb db,BankTable structural,string? institute,CancellationToken ct)
    {
        var table=RegistryTable(structural,institute);
        var version=await Latest(db,table.Signature,ct);
        // Keep historic approvals usable only for the same institute.
        // Never bypass a paused scoped version.
        if(version is null&&institute is not null)
        {
            var legacy=await Latest(db,structural.Signature,ct);
            if(legacy?.InstituteHint==institute)return (structural,legacy);
        }
        return (table,version);
    }
    private static async Task<int> SaveFormat(TaxoraDb db,BankTable table,FormatRow? version,BankTableMapping mapping,string? institute,Guid actor,CancellationToken ct)
    {
        var json=JsonSerializer.Serialize(mapping,JsonOptions);
        var next=version?.Version??0;
        if(version is null||!version.Enabled||JsonSerializer.Serialize(Mapping(version),JsonOptions)!=json||version.InstituteHint!=institute)
        {
            next++;
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "BankImportFormatVersions" ("Signature","Version","MappingJson","Enabled","ActorId","CreatedAt","InstituteHint")
                VALUES ({table.Signature},{next},{json},true,{actor},{DateTimeOffset.UtcNow},{institute})
                """,ct);
        }
        return next;
    }
    private static bool ValidInstitute(string? institute)=>institute is null||SwedishClearingRegistry.IsInstitute(institute);
    private static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    private static bool Intact(CaseRow row)=>Hash(row.Original)==row.Sha256;
    private static string PreviewHash(CaseRow row,BankTableMapping mapping,BankTableProjection result)=>
        Hash(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{row.Id,row.Revision,row.Sha256,mapping,result.Csv},JsonOptions)));
    private static BankTableMapping? Mapping(FormatRow? version)=>version is {Enabled:true}
        ?JsonSerializer.Deserialize<BankTableMapping>(version.MappingJson,JsonOptions):null;


    private static Task<Guid> BoundAccount(TaxoraDb db,Guid org,string signature,int version,string identity,CancellationToken ct)=>
        db.Database.SqlQuery<Guid>($"""
            SELECT "AccountId" AS "Value" FROM "BankIntakeAccountBindings"
            WHERE "OrganizationId"={org} AND "Signature"={signature} AND "Version"={version} AND "IdentityKey"={identity}
            """).SingleOrDefaultAsync(ct);

    // One writer for both admin and automatic paths. Caller owns the serializable
    // transaction; no mutations occur on overlap/account conflict.
    internal sealed record Published(Guid BatchId,bool Duplicate);
    internal static async Task<Published?> Publish(TaxoraDb db,CaseRow row,Guid account,Guid actor,
        BankTable table,BankTableProjection p,int version,string reason,bool notify,CancellationToken ct)
    {
        var today=Today();var start=p.Start!.Value;var end=p.End!.Value;
        var parsed=BankCsvImport.Parse(p.Csv,start,end,today);
        if(parsed.Error is not null||parsed.Rows.Count!=p.Count)return null;
        if(!await db.BankImportAccounts.AnyAsync(a=>a.Id==account&&a.OrganizationId==row.OrganizationId,ct))return null;
        var existing=await db.BankImportBatches.AsNoTracking().SingleOrDefaultAsync(b=>b.AccountId==account&&b.Fingerprint==parsed.Fingerprint,ct);
        if(await (from b in db.BankImportBatches join a in db.BankImportAccounts on b.AccountId equals a.Id
            where a.OrganizationId==row.OrganizationId&&a.Id!=account&&b.Fingerprint==parsed.Fingerprint select b.Id).AnyAsync(ct))
            return null;
        Guid batchId;
        if(existing is not null)batchId=existing.Id;
        else
        {
            if(await db.BankImportBatches.AnyAsync(b=>b.AccountId==account&&b.PeriodStart<=end&&b.PeriodEnd>=start,ct))return null;
            var batch=new BankImportBatch{AccountId=account,PeriodStart=start,PeriodEnd=end,
                Fingerprint=parsed.Fingerprint!,OriginalCsv=p.Csv!,WorkbookFormat="mapped-table-v1",
                RowCount=parsed.Rows.Count,CreatedByUserId=actor};
            db.BankImportBatches.Add(batch);
            db.BankImportTransactions.AddRange(parsed.Rows.Select((x,i)=>new BankImportTransaction{BatchId=batch.Id,RowNumber=i+1,
                BookingDate=x.BookingDate,Description=x.Description,Amount=x.Amount}));
            await db.SaveChangesAsync(ct);
            batchId=batch.Id;
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "BankAiJobs" ("BatchId","State","UpdatedAt") VALUES ({batchId},'queued',now())
                ON CONFLICT ("BatchId") DO NOTHING
                """,ct);
        }
        var now=DateTimeOffset.UtcNow;
        var changed=await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "BankIntakeCases" SET "BatchId"={batchId},"ResolvedAt"={now},"ResolvedBy"={actor},
                "FormatSignature"={table.Signature},"FormatVersion"={version},"ResolutionReason"={reason},"Revision"={Guid.NewGuid()}
            WHERE "Id"={row.Id} AND "Revision"={row.Revision} AND "ResolvedAt" IS NULL AND "WithdrawnAt" IS NULL
            """,ct);
        if(changed!=1)throw new DBConcurrencyException("Intake revision changed");
        if(notify)
        {
            await ReviewCompletionNotifications.AddAsync(db,row.OrganizationId,row.UploadedBy,
                "Ditt kontoutdrag är kontrollerat och transaktionerna finns nu i Taxora.",ct);
        }
        return new(batchId,existing is not null);
    }

    // Both initial upload and replay use the same guarded import path.
    // Caller owns the transaction. An unknown or ambiguous bank/structure or
    // unverified account stays pending; approval never establishes ownership.
    internal static async Task<Published?> TryApprovedImport(TaxoraDb db,CaseRow row,Guid actor,bool notify,CancellationToken ct,bool blindTest=false)
    {
        if(blindTest)return null;
        if(row.ResolvedAt is not null||!Intact(row)||await Organization(db,row.UploadedBy,ct)!=row.OrganizationId)return null;
        var candidates=BankDocumentReader.Candidates(row.Original,row.Extension);
        if(candidates.Length!=1)return null;
        var structural=candidates[0];
        var institute=BankTableImport.BankHint(row.FileName,structural);
        var (table,version)=await FindFormat(db,structural,institute,ct);
        if(version is not {Enabled:true}||version.InstituteHint!=institute||Mapping(version) is not { } mapping)return null;
        var projection=BankTableImport.Project(table,mapping,Today());
        if(projection.Error is not null)return null;
        var key=BankTableImport.VerifiedIdentityKey(table,mapping,row.OrganizationId);
        if(key is null)return null;
        var account=await BoundAccount(db,row.OrganizationId,table.Signature,version.Version,key,ct);
        if(account==Guid.Empty)return null;
        return await Publish(db,row,account,actor,table,projection,version.Version,"Automatisk import med godkänd mall och verifierat konto",notify,ct);
    }

    public static void MapBankIntakeEndpoints(this WebApplication app)
    {
        var group=app.MapGroup("/api/bank-intake").RequireAuthorization();
        group.MapGet("",async(HttpContext http,TaxoraDb db,CancellationToken ct)=>{
            http.Response.Headers.CacheControl="no-store, private";
            if(Actor(http) is not Guid user || await Organization(db,user,ct) is not Guid org)return Results.Forbid();
            if(!Enabled(http))return Results.Ok(new{enabled=false,pending=0,resolved=0,items=Array.Empty<object>()});
            // Count all pending cases, independent of the recent list limit.
            var pending=await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM "BankIntakeCases" WHERE "OrganizationId"={org} AND "ResolvedAt" IS NULL AND "WithdrawnAt" IS NULL""").SingleAsync(ct);
            var items=await db.Database.SqlQuery<CaseSummary>($"""
                SELECT "Id","FileName","Extension","Revision","CreatedAt","ResolvedAt" FROM "BankIntakeCases"
                WHERE "OrganizationId"={org} AND "WithdrawnAt" IS NULL ORDER BY "CreatedAt" DESC,"Id" LIMIT 100
                """).ToListAsync(ct);
            // Do not expose filename/account details in the customer's status feed.
            var resolved=await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM "BankIntakeCases" WHERE "OrganizationId"={org} AND "ResolvedAt" IS NOT NULL""").SingleAsync(ct);
            return Results.Ok(new{enabled=true,pending,resolved,items=items.Select(i=>new{i.Id,i.Extension,i.Revision,i.CreatedAt,i.ResolvedAt})});
        });
        group.MapPost("",async(HttpContext http,IAntiforgery csrf,TaxoraDb db,IConfiguration config,CancellationToken ct)=>{
            http.Response.Headers.CacheControl="no-store, private";
            if(Actor(http) is not Guid user || await Organization(db,user,ct) is not Guid org)return Results.Forbid();
            if(!Enabled(http))return Results.NotFound();
            if(!await csrf.IsRequestValidAsync(http)||!http.Request.HasFormContentType)return Results.BadRequest();
            var form=await http.Request.ReadFormAsync(ct);
            if(form.Files.Count!=1)return Results.BadRequest();
            var file=form.Files[0];var name=Path.GetFileName(file.FileName.Replace('\\','/'));
            var ext=Path.GetExtension(name).ToLowerInvariant();
            if(ext is not (".csv" or ".xls" or ".xlsx")||name.Length is <1 or >300||name.Any(char.IsControl)||
                file.Length<1||file.Length>(ext==".csv"?1_000_000:2_000_000))return Results.BadRequest(new{message="Filen är tom, för stor eller har ett format som inte stöds."});
            using var stream=new MemoryStream();await file.CopyToAsync(stream,ct);var bytes=stream.ToArray();
            if(bytes.Length!=file.Length)return Results.BadRequest();
            // Preserve a bounded supported original; never execute or render it inline.
            if(ext==".xlsx"&&!bytes.AsSpan().StartsWith(new byte[]{0x50,0x4b,0x03,0x04}) ||
               ext==".xls"&&!bytes.AsSpan().StartsWith(new byte[]{0xd0,0xcf,0x11,0xe0,0xa1,0xb1,0x1a,0xe1}) ||
               ext==".csv"&&!BankDocumentReader.IsCsvText(bytes))return Results.BadRequest(new{message="Filtypen stämmer inte med innehållet."});
            var sha=Hash(bytes);var id=Guid.NewGuid();var rev=Guid.NewGuid();var now=DateTimeOffset.UtcNow;
            try
            {
                await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
                if(await Organization(db,user,ct)!=org)return Results.Forbid();
                var existing=await db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM "BankIntakeCases" WHERE "OrganizationId"={org} AND "Sha256"={sha} AND "WithdrawnAt" IS NULL""").SingleOrDefaultAsync(ct);
                if(existing!=Guid.Empty){await tx.CommitAsync(ct);return Results.Ok(new{id=existing,alreadyPresent=true});}
                var count=await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM "BankIntakeCases" WHERE "OrganizationId"={org} AND "ResolvedAt" IS NULL AND "WithdrawnAt" IS NULL""").SingleAsync(ct);
                if(count>=100)return Results.Conflict(new{message="Du har redan flera underlag under kontroll. Kontakta support."});
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO "BankIntakeCases" ("Id","OrganizationId","UploadedBy","FileName","Extension","Sha256","Original","Revision","CreatedAt")
                    VALUES ({id},{org},{user},{name},{ext},{sha},{bytes},{rev},{now})
                    """,ct);

                var imported=await TryApprovedImport(db,new CaseRow{Id=id,OrganizationId=org,UploadedBy=user,
                    Revision=rev,Original=bytes,Extension=ext,FileName=name,Sha256=sha},user,false,ct,BlindTest(config)||AiFirst(config));
                await tx.CommitAsync(ct);
                return Results.Ok(new{id,alreadyPresent=false,imported=imported is not null,duplicate=imported?.Duplicate??false});
            }
            catch(Exception e) when(e is DBConcurrencyException || e is PostgresException {SqlState:"23505" or "40001" or "40P01"} ||
                 e is DbUpdateException {InnerException:PostgresException {SqlState:"23505" or "40001" or "40P01"}})
            {return Results.Conflict(new{message="En samtidig uppladdning ändrade uppgifterna. Försök igen."});}
        }).RequireRateLimiting("profile-update").WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(3_000_000));
        group.MapPost("/{id:guid}/withdraw",async(Guid id,WithdrawInput input,HttpContext http,IAntiforgery csrf,TaxoraDb db,CancellationToken ct)=>{
            if(Actor(http) is not Guid user||await Organization(db,user,ct) is not Guid org)return Results.Forbid();
            if(!Enabled(http))return Results.NotFound();
            if(!await csrf.IsRequestValidAsync(http)||input.Revision==Guid.Empty)return Results.BadRequest();
            var changed=await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE "BankIntakeCases" SET "WithdrawnAt"={DateTimeOffset.UtcNow},"WithdrawnBy"={user},"Revision"={Guid.NewGuid()}
                WHERE "Id"={id} AND "OrganizationId"={org} AND "Revision"={input.Revision}
                  AND "ResolvedAt" IS NULL AND "WithdrawnAt" IS NULL
                  AND EXISTS (SELECT 1 FROM "OrganizationMembers" m WHERE m."OrganizationId"={org} AND m."UserId"={user}
                    AND m."Role" IN ('owner','admin'))
                """,ct);
            return changed==1?Results.Ok(new{withdrawn=true}):Results.Conflict(new{message="Underlaget har ändrats eller redan importerats."});
        }).RequireRateLimiting("profile-update");
        group.MapGet("/{id:guid}/original",async(Guid id,HttpContext http,TaxoraDb db,CancellationToken ct)=>{
            http.Response.Headers.CacheControl="no-store, private";
            if(Actor(http) is not Guid user||await Organization(db,user,ct) is not Guid org)return Results.Forbid();
            if(!Enabled(http))return Results.NotFound();
            // Tenant predicate before fetching the original.
            var row=await db.Database.SqlQuery<CaseRow>($"""
                SELECT "Id","OrganizationId","UploadedBy","FileName","Extension","Sha256","Original","Revision","CreatedAt","BatchId","ResolvedAt"
                FROM "BankIntakeCases" WHERE "Id"={id} AND "OrganizationId"={org}
                """).SingleOrDefaultAsync(ct);
            if(row is null)return Results.NotFound();
            if(!Intact(row))return Results.Conflict();
            http.Response.Headers["X-Content-Type-Options"]="nosniff";
            return Results.File(row.Original,"application/octet-stream",row.FileName);
        });
    }

    // Mounted inside the existing current-MFA superadmin filter.
    public static void MapAdmin(RouteGroupBuilder parent)
    {
        var group=parent.MapGroup("");
        group.AddEndpointFilter(async(context,next)=>!Enabled(context.HttpContext)?Results.NotFound():await next(context));
        group.MapGet("/bank-intake",async(TaxoraDb db,IConfiguration config,CancellationToken ct)=>{
            var items=await db.Database.SqlQuery<AdminSummary>($"""
                SELECT c."Id",c."FileName",c."CreatedAt",o."DisplayName" AS "Organization"
                FROM "BankIntakeCases" c JOIN "Organizations" o ON o."Id"=c."OrganizationId"
                WHERE c."ResolvedAt" IS NULL AND c."WithdrawnAt" IS NULL ORDER BY c."CreatedAt",c."Id" LIMIT 100
                """).ToListAsync(ct);
            var total=await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM "BankIntakeCases" WHERE "ResolvedAt" IS NULL AND "WithdrawnAt" IS NULL""").SingleAsync(ct);
            return Results.Ok(new{items,total,blindTestEnabled=BlindTest(config),aiFirstEnabled=AiFirst(config),assistantEnabled=DocumentAssistant.Enabled(config)});
        });
        // Standalone analysis of an unseen original: no case, tenant data lookup,
        // registry query, journal write or persistent report.
        group.MapPost("/bank-intake/document-test",async(HttpContext http,IAntiforgery csrf,IConfiguration config,
            IHttpClientFactory clients,CancellationToken ct)=>{
            if(Actor(http) is not Guid actor||!await csrf.IsRequestValidAsync(http)||!http.Request.HasFormContentType)return Results.BadRequest();
            if(await AdminSession.ActiveRole(http,actor,config)!="superadmin")return Results.Forbid();
            if(!BlindTest(config))return Results.NotFound();
            var analyzer=new DocumentIntelligenceAnalyzer(config,clients);
            if(!analyzer.Enabled&&!DocumentAssistant.Enabled(config))return Results.Conflict(new{message="Dokumentintelligens är inte aktiverad."});
            http.Response.Headers.CacheControl="no-store, private";
            var form=await http.Request.ReadFormAsync(ct);
            if(form.Files.Count!=1)return Results.BadRequest(new{message="Välj ett dokument."});
            var file=form.Files[0];
            var ext=Path.GetExtension(file.FileName).ToLowerInvariant();
            if(!DocumentBlindTestInput.Supported(ext)||file.Length is <1 or >DocumentBlindTestInput.MaxBytes)
                return Results.BadRequest(new{message="Testet stöder PDF, JPG, PNG, WebP, XLS, XLSX, CSV, TSV, TXT och DOCX upp till 5 MiB."});
            using var stream=new MemoryStream();
            await file.CopyToAsync(stream,ct);
            var original=stream.ToArray();
            if(original.Length!=file.Length||!DocumentBlindTestInput.Matches(original,ext))
                return Results.BadRequest(new{message="Filtypen stämmer inte med innehållet eller dokumentets expansionsgräns överskrids."});
            if(DocumentAssistant.Enabled(config))
            {
                var question=form["question"].ToString().Trim();
                if(question.Length>1000)return Results.BadRequest(new{message="Ange en fråga på högst 1000 tecken."});
                var understood=await new DocumentAssistant(config,clients).AnalyzeAsync(original,ext,
                    string.IsNullOrEmpty(question)?"Undersök originalet och berätta vad det är, vem som utfärdat det och vilka uppgifter du hittar.":question,ct);
                if(await AdminSession.ActiveRole(http,actor,config)!="superadmin")return Results.Forbid();
                return Results.Ok(understood);
            }
            var result=await analyzer.AnalyzeAsync(original,ext,ct);
            if(await AdminSession.ActiveRole(http,actor,config)!="superadmin")return Results.Forbid();
            return Results.Ok(result);
        }).RequireRateLimiting("profile-update").WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(6*1024*1024));
        group.MapGet("/bank-intake/{id:guid}",async(Guid id,string? signature,string? institute,TaxoraDb db,IConfiguration config,IHttpClientFactory clients,HttpContext http,CancellationToken ct)=>{
            var row=await Case(db,id,ct);
            if(row is null||row.ResolvedAt is not null)return Results.NotFound();
            if(!Intact(row))return Results.Conflict();
            http.Response.Headers.CacheControl="no-store, private";
            var aiFirst=AiFirst(config);
            // Do not classify or reject an original on the detail/read path.
            // Legacy candidates are used only outside AI-first analysis.
            var candidates=aiFirst?Array.Empty<BankTable>():BankDocumentReader.Candidates(row.Original,row.Extension);
            var table=signature is null?(candidates.Length==1?candidates[0]:null):candidates.SingleOrDefault(t=>t.Signature==signature);
            var bankHint=aiFirst?null:BankTableImport.BankHint(row.FileName,table);
            var selectedInstitute=institute is null?bankHint:string.IsNullOrEmpty(institute)?null:institute;
            if(!ValidInstitute(selectedInstitute))return Results.BadRequest();
            var blind=BlindTest(config);
            var version=table is null||blind?null:(await FindFormat(db,table,selectedInstitute,ct)).Version;
            var accounts=await db.BankImportAccounts.AsNoTracking().Where(a=>a.OrganizationId==row.OrganizationId)
                .OrderBy(a=>a.Label).Select(a=>new{a.Id,a.Label,a.Kind}).Take(100).ToListAsync(ct);
            return Results.Ok(new{row.Id,row.FileName,row.Revision,row.CreatedAt,
                headers=table?.Headers,signature=table?.Signature,error=!aiFirst&&table is null?"unsupported_table":null,layouts=candidates.Select(t=>new BankLayoutOption(t.Signature,t.Layout,t.Headers,t.Rows.Length)),raw=aiFirst?null:BankDocumentReader.InspectRaw(row.Original,row.Extension),bankHint,selectedInstitute,learnedInstitute=version is {Enabled:true}?version.InstituteHint:null,institutes=SwedishClearingRegistry.Institutes(),version=version?.Version??0,
                approved=version?.Enabled==true,blindTestEnabled=blind,assistantEnabled=DocumentAssistant.Enabled(config),aiEnabled=new BankFormatAiProposer(config,clients).Enabled,
                zeroShotEnabled=config.GetValue<bool>("AccountingAI:DocumentIntelligenceEnabled")&&new BankFormatAiProposer(config,clients).Enabled,proposal=aiFirst||blind||table is null?null:Mapping(version)??BankTableImport.Suggest(table),
                dateFormats=BankInterpretationProfile.DateFormats,accounts});
        });
        group.MapGet("/bank-intake/{id:guid}/original",async(Guid id,HttpContext http,TaxoraDb db,CancellationToken ct)=>{
            var row=await Case(db,id,ct);
            if(row is null||row.ResolvedAt is not null)return Results.NotFound();
            if(!Intact(row))return Results.Conflict();
            http.Response.Headers["X-Content-Type-Options"]="nosniff";
            return Results.File(row.Original,"application/octet-stream",row.FileName);
        });

        // V3 understanding is a separate read-only request. The client can show
        // the answer immediately and prepare a bank projection only afterwards.
        group.MapPost("/bank-intake/{id:guid}/understand",async(Guid id,AnalysisInput input,HttpContext http,IAntiforgery csrf,
            TaxoraDb db,IConfiguration config,IHttpClientFactory clients,IDataProtectionProvider protection,CancellationToken ct)=>{
            if(Actor(http) is not Guid actor||!await csrf.IsRequestValidAsync(http))return Results.BadRequest();
            if(await AdminSession.ActiveRole(http,actor,config)!="superadmin")return Results.Forbid();
            if(!DocumentAssistant.Enabled(config))return Results.NotFound();
            var question=input.Question?.Trim();
            if(string.IsNullOrEmpty(question)||question.Length>1000)return Results.BadRequest(new{message="Ange en fråga på högst 1000 tecken."});
            http.Response.Headers.CacheControl="no-store, private";
            var row=await Case(db,id,ct);
            if(row is null||row.ResolvedAt is not null||row.Revision!=input.Revision||!Intact(row))return Results.Conflict();
            var conversations=new BankAnalysisContinuation(protection);
            if(!conversations.TryRead(input.Continuation,id,row.Revision,actor,DateTimeOffset.UtcNow,out var previous))
                return Results.Conflict(new{message="Analyskontexten har löpt ut. Starta en ny analys."});
            var instruction=JsonSerializer.Serialize(new{previousDiscussion=previous,request=question},JsonOptions);
            var result=await new DocumentAssistant(config,clients).AnalyzeAsync(row.Original,row.Extension,instruction,ct);
            if(await AdminSession.ActiveRole(http,actor,config)!="superadmin")return Results.Forbid();
            var latest=await Case(db,id,ct);
            if(latest is null||latest.ResolvedAt is not null||latest.Revision!=input.Revision||!Intact(latest))return Results.Conflict();
            var continuation=conversations.IssueUnderstanding(id,row.Revision,actor,DateTimeOffset.UtcNow,previous,question,result);
            return Results.Ok(new{result.Identity,result.Document,result.Answer,result.Status,result.Attempts,result.Diagnostics,continuation});
        }).RequireRateLimiting("profile-update");

        group.MapPost("/bank-intake/{id:guid}/analyze",async(Guid id,AnalysisInput input,HttpContext http,IAntiforgery csrf,
            TaxoraDb db,IConfiguration config,IHttpClientFactory clients,IDataProtectionProvider protection,CancellationToken ct)=>{
            if(Actor(http) is not Guid actor||!await csrf.IsRequestValidAsync(http))return Results.BadRequest();
            var question=input.Question?.Trim();
            if(string.IsNullOrEmpty(question)||question.Length>1000)return Results.BadRequest(new{message="Ange en instruktion på högst 1000 tecken."});
            if(await AdminSession.ActiveRole(http,actor,config)!="superadmin")return Results.Forbid();
            http.Response.Headers.CacheControl="no-store, private";
            var row=await Case(db,id,ct);
            if(row is null||row.ResolvedAt is not null||row.Revision!=input.Revision||!Intact(row))return Results.Conflict();
            var ai=new BankFormatAiProposer(config,clients);
            if(!ai.Enabled)return Results.NotFound();
            var zeroShot=AiFirst(config);
            var candidates=zeroShot?Array.Empty<BankTable>():BankDocumentReader.Candidates(row.Original,row.Extension);
            var bankHint=zeroShot?null:BankTableImport.BankHint(row.FileName,candidates.Length==1?candidates[0]:null);
            if(BlindTest(config)&&!zeroShot)return Results.Conflict(new{message="Blindtest kräver att dokumentintelligens är aktiverad."});
            var conversations=new BankAnalysisContinuation(protection);
            BankAnalysisContinuation.Turn[] previous=[];
            if(zeroShot&&!conversations.TryRead(input.Continuation,id,row.Revision,actor,DateTimeOffset.UtcNow,out previous))
                return Results.Conflict(new{message="Analyskontexten har löpt ut eller ändrats. Starta en ny blindanalys."});
            var approved=new List<BankFormatAiProposer.Proposal>();
            foreach(var table in zeroShot?Array.Empty<BankTable>():candidates)
            {
                var format=await FindFormat(db,table,bankHint,ct);
                if(format.Version?.InstituteHint==bankHint&&Mapping(format.Version) is { } mapping)
                    approved.Add(new(table.Signature,mapping));
            }
            // A fresh run has no prior context. On continuation, only protected
            // same-case context is accepted, and the original is always re-tested.
            var instruction=zeroShot
                ?JsonSerializer.Serialize(new{previousDiscussion=previous,request=question},JsonOptions)
                :JsonSerializer.Serialize(new{previousDiscussion=(input.History??[]).TakeLast(3).Select(t=>new{
                    question=(t.Question??"").Length>500?t.Question![..500]:t.Question??"",
                    answer=(t.Answer??"").Length>700?t.Answer![..700]:t.Answer??""
                }).ToArray(),request=question},JsonOptions);
            var result=await ai.AnalyzeAsync(candidates,bankHint,Today(),ct,row.Extension==".csv"?row.Original:null,
                instruction,input.Mapping,input.Signature,approved,row.Original,row.Extension);
            if(await AdminSession.ActiveRole(http,actor,config)!="superadmin")return Results.Forbid();
            var latest=await Case(db,id,ct);
            if(latest is null||latest.ResolvedAt is not null||latest.Revision!=input.Revision||!Intact(latest))return Results.Conflict();
            var continuation=zeroShot?conversations.Issue(id,row.Revision,actor,DateTimeOffset.UtcNow,previous,question,result):null;
            return Results.Ok(new{proposal=result.Proposal?.Mapping,signature=result.Proposal?.Signature,
                headers=result.Proposal?.Headers,result.Answer,result.Status,result.Attempts,result.Calls,result.Document,result.Transactions,continuation});
        }).RequireRateLimiting("profile-update");
        group.MapPost("/bank-intake/{id:guid}/preview",async(Guid id,PreviewInput input,HttpContext http,IAntiforgery csrf,TaxoraDb db,CancellationToken ct)=>{
            if(!await csrf.IsRequestValidAsync(http))return Results.BadRequest();
            var row=await Case(db,id,ct);
            if(row is null||row.ResolvedAt is not null||row.Revision!=input.Revision||!Intact(row))return Results.Conflict();
            if(input.Mapping is null||!ValidInstitute(input.InstituteHint))return Results.BadRequest();
            var replay=BankSourcePlan.Select(row.Original,row.Extension,input.Signature,input.Mapping);
            var table=replay.Table;
            if(table is null)return Results.BadRequest(new{message="Tolkningen kan inte verifieras mot originalet: "+replay.Error});
            if(JsonSerializer.Serialize(input.Mapping,JsonOptions).Length>1000)
                return Results.BadRequest(new{message="Tolkningen ryms inte i importens revisionshistorik. Ingen import har gjorts."});
            var p=BankTableImport.Project(table,input.Mapping,Today());
            if(p.Error is not null)return Results.BadRequest(new{message="Valideringen misslyckades: "+p.Error+(p.FailedRow is int n?$" (transaktionsrad {n}, {p.FailedField})":"")});
            var parsed=BankCsvImport.Parse(p.Csv,p.Start!.Value,p.End!.Value,Today());
            if(parsed.Error is not null)return Results.BadRequest();
            var version=table.SourceRanges is null?null:(await FindFormat(db,table,input.InstituteHint,ct)).Version;
            return Results.Ok(new{p.Start,p.End,p.Count,canBind=BankTableImport.VerifiedIdentityKey(table,input.Mapping,row.OrganizationId) is not null,
                caseSpecific=table.SourceRanges is not null,version=version?.Version,excludedRows=table.ExcludedRows.Length,
                previewHash=PreviewHash(row,input.Mapping,p),
                debit=parsed.Rows.Where(x=>x.Amount<0).Sum(x=>x.Amount),credit=parsed.Rows.Where(x=>x.Amount>0).Sum(x=>x.Amount),
                sample=parsed.Rows.Take(5).Select(x=>new{x.BookingDate,x.Description,x.Amount})});
        }).RequireRateLimiting("profile-update");
        // Approve structural knowledge independently of a customer's account.
        group.MapPost("/bank-intake/{id:guid}/learn",async(Guid id,ResolveInput input,HttpContext http,IAntiforgery csrf,
            IConfiguration config,TaxoraDb db,CancellationToken ct)=>{
            if(BlindTest(config))return BlindWriteBlocked();
            if(input.Mapping?.SourceRanges is not null)
                return Results.BadRequest(new{message="Denna tolkning gäller originalet och kan granskas och importeras, men är inte en generell bankmall."});
            if(Actor(http) is not Guid actor||!await csrf.IsRequestValidAsync(http)||!input.Confirmed||
               input.Mapping is null||input.ExpectedVersion<0||
               (input.InstituteHint is not null&&!SwedishClearingRegistry.IsInstitute(input.InstituteHint)))
                return Results.BadRequest();
            try
            {
                await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
                var row=await Case(db,id,ct);
                if(row is null||row.ResolvedAt is not null||row.Revision!=input.Revision||!Intact(row))return Results.Conflict();
                var table=BankDocumentReader.Select(row.Original,row.Extension,input.Signature);
                if(table is null)return Results.BadRequest();
                var p=BankTableImport.Project(table,input.Mapping,Today());
                if(p.Error is not null||input.PreviewHash!=PreviewHash(row,input.Mapping,p))return Results.Conflict();
                var format=await FindFormat(db,table,input.InstituteHint,ct);
                table=format.Table;var version=format.Version;
                if((version?.Version??0)!=input.ExpectedVersion)return Results.Conflict();
                if(await AdminSession.ActiveRole(http,actor,config)!="superadmin")return Results.Forbid();
                var next=await SaveFormat(db,table,version,input.Mapping,input.InstituteHint,actor,ct);
                await tx.CommitAsync(ct);
                return Results.Ok(new{version=next,message="Importmallen har sparats. Kundens underlag väntar på verifierat konto."});
            }
            catch(PostgresException e) when(e.SqlState is "23505" or "40001" or "40P01"){return Results.Conflict();}
        }).RequireRateLimiting("profile-update");
        group.MapPost("/bank-intake/{id:guid}/resolve",async(Guid id,ResolveInput input,HttpContext http,IAntiforgery csrf,
            IConfiguration config,TaxoraDb db,CancellationToken ct)=>{
            if(BlindTest(config))return BlindWriteBlocked();
            if(Actor(http) is not Guid actor||!await csrf.IsRequestValidAsync(http)||!input.Confirmed||
               input.Mapping is null||input.AccountId==Guid.Empty||input.Reason is not {Length:>0 and <=500}||
               string.IsNullOrWhiteSpace(input.Reason)||input.Reason.Any(char.IsControl)||input.ExpectedVersion<0|| (input.InstituteHint is not null&&!SwedishClearingRegistry.IsInstitute(input.InstituteHint)))
                return Results.BadRequest(new{message="Verifiera kontot, SEK, kolumner och beloppstecken mot originalet."});
            try
            {
                await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
                var row=await Case(db,id,ct);
                if(row is null||row.Revision!=input.Revision||row.ResolvedAt is not null||!Intact(row))return Results.Conflict();
                if(await Organization(db,row.UploadedBy,ct)!=row.OrganizationId)return Results.Conflict(new{message="Uppladdarens behörighet har ändrats."});
                var account=await db.BankImportAccounts.AsNoTracking().SingleOrDefaultAsync(a=>a.Id==input.AccountId&&a.OrganizationId==row.OrganizationId,ct);
                if(account is null)return Results.Conflict(new{message="Verifierat konto saknas."});
                var replay=BankSourcePlan.Select(row.Original,row.Extension,input.Signature,input.Mapping);
                var table=replay.Table;
                if(table is null)return Results.BadRequest(new{message="Tolkningen kan inte verifieras mot originalet: "+replay.Error});
                if(JsonSerializer.Serialize(input.Mapping,JsonOptions).Length>1000)return Results.BadRequest();
                var today=Today();var p=BankTableImport.Project(table,input.Mapping,today);
                if(p.Error is not null||input.PreviewHash!=PreviewHash(row,input.Mapping,p))return Results.Conflict(new{message="Förhandsgranskningen har ändrats. Validera på nytt."});
                var start=p.Start!.Value;var end=p.End!.Value;
                var parsed=BankCsvImport.Parse(p.Csv,start,end,today);
                if(parsed.Error is not null||parsed.Rows.Count!=p.Count)return Results.BadRequest();
                var format=await FindFormat(db,table,input.InstituteHint,ct);
                table=format.Table;var version=format.Version;
                if((version?.Version??0)!=input.ExpectedVersion)return Results.Conflict(new{message="Importmallen har ändrats. Öppna ärendet igen."});
                // Recheck the active MFA session after processing the original.
                if(await AdminSession.ActiveRole(http,actor,config)!="superadmin")return Results.Forbid();
                var next=await SaveFormat(db,table,version,input.Mapping,input.InstituteHint,actor,ct);
                var now=DateTimeOffset.UtcNow;
                if(input.BindAccount)
                {
                    var key=BankTableImport.VerifiedIdentityKey(table,input.Mapping,row.OrganizationId);
                    if(key is null)return Results.BadRequest(new{message="Explicit bank, full kontoidentitet och SEK saknas. Ingen automatisk koppling kan skapas."});
                    var bound=await BoundAccount(db,row.OrganizationId,table.Signature,next,key,ct);
                    if(bound!=Guid.Empty&&bound!=account.Id)return Results.Conflict(new{message="Kontoidentiteten är redan kopplad till ett annat konto."});
                    if(bound==Guid.Empty)await db.Database.ExecuteSqlInterpolatedAsync($"""
                        INSERT INTO "BankIntakeAccountBindings" ("OrganizationId","Signature","Version","IdentityKey","AccountId","ActorId","CreatedAt")
                        VALUES ({row.OrganizationId},{table.Signature},{next},{key},{account.Id},{actor},{now})
                        """,ct);
                }
                var published=await Publish(db,row,account.Id,actor,table,p,next,input.Reason,true,ct);
                if(published is null)return Results.Conflict(new{message="Överlappande utdrag eller kontokonflikt. Ingen transaktion importerades."});
                await tx.CommitAsync(ct);
                return Results.Ok(new{message="Kontoutdraget är granskat och importerat. Företagaren har fått ett meddelande.",batchId=published.BatchId,version=next});
            }
            catch(Exception e) when(e is DBConcurrencyException || e is PostgresException {SqlState:"23505" or "40001" or "40P01" or "23514"} ||
                 e is DbUpdateException {InnerException:PostgresException {SqlState:"23505" or "40001" or "40P01" or "23514"}})
            {return Results.Conflict(new{message="Ärendet ändrades samtidigt. Ingen ny import sparades."});}
        }).RequireRateLimiting("profile-update");
        // Bounded replay: each case is independently transactional and a
        // conflict never rolls back an unrelated customer's successful import.
        group.MapPost("/bank-intake/replay",async(HttpContext http,IAntiforgery csrf,IConfiguration config,TaxoraDb db,CancellationToken ct)=>{
            if(BlindTest(config))return BlindWriteBlocked();
            if(AiFirst(config))return Results.Conflict(new{message="AI-första flödet kräver granskning av varje original före import."});
            if(Actor(http) is not Guid actor||!await csrf.IsRequestValidAsync(http))return Results.BadRequest();
            var ids=await db.Database.SqlQuery<Guid>($"""
                SELECT "Id" AS "Value" FROM "BankIntakeCases"
                WHERE "ResolvedAt" IS NULL AND "WithdrawnAt" IS NULL ORDER BY "CreatedAt","Id" LIMIT 100
                """).ToListAsync(ct);
            var imported=0;var conflicts=0;
            foreach(var id in ids)
            {
                if(await AdminSession.ActiveRole(http,actor,config)!="superadmin")break;
                try
                {
                    await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
                    var row=await Case(db,id,ct);
                    if(row is not null&&await TryApprovedImport(db,row,actor,true,ct,BlindTest(config)) is not null)
                    {await tx.CommitAsync(ct);imported++;}
                }
                catch(Exception e) when(e is DBConcurrencyException || e is PostgresException {SqlState:"23505" or "40001" or "40P01" or "23514"} ||
                    e is DbUpdateException {InnerException:PostgresException {SqlState:"23505" or "40001" or "40P01" or "23514"}})
                {conflicts++;}
                finally{db.ChangeTracker.Clear();}
            }
            return Results.Ok(new{imported,conflicts,checkedCount=ids.Count});
        }).RequireRateLimiting("profile-update");
        group.MapGet("/bank-formats",async(TaxoraDb db,CancellationToken ct)=>Results.Ok(await db.Database.SqlQuery<FormatRow>($"""
            SELECT "Signature","Version","MappingJson","Enabled","CreatedAt","InstituteHint" FROM "BankImportFormatVersions"
            ORDER BY "CreatedAt" DESC LIMIT 200
            """).ToListAsync(ct)));
        group.MapPost("/bank-formats/{signature}/revision",async(string signature,FormatInput input,HttpContext http,IAntiforgery csrf,TaxoraDb db,IConfiguration config,CancellationToken ct)=>{
            if(BlindTest(config))return BlindWriteBlocked();
            if(Actor(http) is not Guid actor||!await csrf.IsRequestValidAsync(http)||signature.Length!=64||!signature.All(Uri.IsHexDigit))return Results.BadRequest();
            try
            {
                await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
                var latest=await Latest(db,signature,ct);
                if(latest is null||latest.Version!=input.ExpectedVersion)return Results.Conflict();
                var restore=input.RestoreVersion is int v?await db.Database.SqlQuery<FormatRow>($"""
                    SELECT "Signature","Version","MappingJson","Enabled","CreatedAt","InstituteHint" FROM "BankImportFormatVersions"
                    WHERE "Signature"={signature} AND "Version"={v}
                    """).SingleOrDefaultAsync(ct):null;
                if(input.RestoreVersion is not null&&restore is not {Enabled:true})return Results.BadRequest();
                var json=restore?.MappingJson??latest.MappingJson;var enabled=restore is not null;
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO "BankImportFormatVersions" ("Signature","Version","MappingJson","Enabled","ActorId","CreatedAt","InstituteHint")
                    VALUES ({signature},{latest.Version+1},{json},{enabled},{actor},{DateTimeOffset.UtcNow},{(restore is null?latest.InstituteHint:restore.InstituteHint)})
                    """,ct);
                await tx.CommitAsync(ct);
                return Results.Ok(new{version=latest.Version+1});
            }
            catch(PostgresException e) when(e.SqlState is "23505" or "40001" or "40P01"){return Results.Conflict();}
        }).RequireRateLimiting("profile-update");
    }
}
