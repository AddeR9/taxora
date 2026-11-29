using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Data;

namespace Taxora.Api.Accounting;

public static class BusinessLoanEndpoints
{
    public sealed record CreateInput(string? Label,string? Lender,string? ReferenceSuffix,bool Confirmed);
    public sealed record ArchiveInput(Guid Revision,bool Confirmed);
    private static async Task<(Guid User,Guid Organization)?> Owner(HttpContext http,TaxoraDb db,CancellationToken ct)
    {
        if(!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier),out var user))return null;
        var memberships=await db.OrganizationMembers.AsNoTracking().Where(m=>m.UserId==user).Take(2).ToListAsync(ct);
        if(memberships.Count!=1 || memberships[0].Role is not ("owner" or "admin"))return null;
        return (user,memberships[0].OrganizationId);
    }
    private static object Dto(BusinessLoan loan)=>new {loan.Id,loan.Label,loan.Lender,loan.ReferenceSuffix,
        loan.VehicleId,loan.Revision,loan.CreatedAt,loan.ArchivedAt};
    private static string? Clean(string? value,int maximum)
    {
        var trimmed=value?.Trim();
        return string.IsNullOrWhiteSpace(trimmed)||trimmed.Length>maximum||trimmed.Any(char.IsControl)?null:trimmed;
    }
    public static void MapBusinessLoanEndpoints(this WebApplication app)
    {
        var api=app.MapGroup("/api/business-loans").RequireAuthorization();
        api.MapGet("",async(HttpContext http,TaxoraDb db,CancellationToken ct)=>
        {
            var owner=await Owner(http,db,ct);
            if(owner is null)return Results.StatusCode(403);
            http.Response.Headers.CacheControl="no-store";
            var loans=await db.BusinessLoans.AsNoTracking().Where(l=>l.OrganizationId==owner.Value.Organization)
                .OrderBy(l=>l.ArchivedAt!=null).ThenBy(l=>l.Label).ToListAsync(ct);
            return Results.Ok(loans.Select(Dto));
        });
        // Read-only history of explicitly linked and owner-confirmed notices.
        // Never creates a balance entry, infers payment or changes the loan.
        api.MapGet("/{id:guid}/history",async(Guid id,HttpContext http,TaxoraDb db,CancellationToken ct)=>
        {
            var owner=await Owner(http,db,ct);
            if(owner is null)return Results.StatusCode(403);
            http.Response.Headers.CacheControl="no-store";
            var loan=await db.BusinessLoans.AsNoTracking().SingleOrDefaultAsync(l=>l.Id==id&&l.OrganizationId==owner.Value.Organization,ct);
            if(loan is null)return Results.NotFound();
            var evidence=new List<LoanNoticeEvidence>();
            var options=new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
            var today=DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow,"Europe/Stockholm").DateTime);
            var docs=db.AccountingDocuments.AsNoTracking().Where(d=>d.OrganizationId==owner.Value.Organization&&d.ExcludedAt==null&&
                d.Kind=="invoice"&&d.AnalysisState=="sorted"&&d.PostingHintState=="done"&&d.IncomeStatementJson==null&&
                d.PostingHintsJson!=null&&d.DocumentDate!=null&&d.Currency=="SEK"&&
                (d.Status=="needs_review"||d.Status=="reviewed"));
            await foreach(var d in docs.AsAsyncEnumerable().WithCancellation(ct))
            {
                PostingHint? hint;
                try{hint=System.Text.Json.JsonSerializer.Deserialize<PostingHint>(d.PostingHintsJson!,options);}
                catch(System.Text.Json.JsonException){continue;}
                if(hint is null||hint.IsTestDocument||hint.DocumentKind!="invoice"||hint.Allocation!=null||
                    hint.LoanConfirmation?.LoanId!=loan.Id||hint.LoanIdentity is null||
                    d.GrossAmount is not decimal gross||d.DocumentDate is not DateOnly date||
                    d.VatAmount is not (null or 0m))continue;
                var validation=ExpenseDocumentValidation.Validate(d.Kind,date,d.Supplier,d.Currency,gross,d.VatAmount??0m,false,false,today);
                if(!validation.IsStructurallyValid||LoanPostingPreview.Breakdown(hint.InvoiceLines,gross) is not { } split)continue;
                var identity=hint.LoanIdentity;
                // Validate stored evidence again. Missing balance is still a history observation.
                var verified=LoanRegistrationRules.Extract(new LoanIdentityReading(identity.ContractSuffix,identity.VehicleModel,
                    identity.VehicleRegistration,identity.ReportedBalance,identity.BalanceBasis),hint.InvoiceLines,gross);
                if(verified is null)continue;
                evidence.Add(new(d.Id,date,split.Principal,split.Interest,split.Fees,split.Rounding,
                    verified.ReportedBalance,verified.BalanceBasis));
            }
            return Results.Ok(LoanBalanceRules.Build(evidence));
        });
        api.MapPost("",async(CreateInput input,HttpContext http,TaxoraDb db,IAntiforgery csrf,CancellationToken ct)=>
        {
            var owner=await Owner(http,db,ct);
            if(owner is null)return Results.StatusCode(403);
            http.Response.Headers.CacheControl="no-store";
            if(!await csrf.IsRequestValidAsync(http)||!input.Confirmed)return Results.BadRequest();
            var label=Clean(input.Label,100);var lender=Clean(input.Lender,160);
            var suffix=string.IsNullOrWhiteSpace(input.ReferenceSuffix)?null:input.ReferenceSuffix.Trim();
            if(label is null||lender is null||suffix is not null&&(suffix.Length!=4||suffix.Any(c=>c is < '0' or > '9')))
                return Results.BadRequest(new {message="Ange namn och långivare. Avtalets fyra sista siffror är frivilliga."});
            var normalized=label.ToUpperInvariant();
            if(normalized.Length>100)return Results.BadRequest();
            var loan=new BusinessLoan {OrganizationId=owner.Value.Organization,CreatedByUserId=owner.Value.User,
                Label=label,NormalizedLabel=normalized,Lender=lender,ReferenceSuffix=suffix};
            db.BusinessLoans.Add(loan);
            try{await db.SaveChangesAsync(ct);}
            catch(DbUpdateException ex) when(ex.InnerException is PostgresException {SqlState:"23505"})
            {return Results.Conflict(new {message="Ett lån med samma namn finns redan. Välj ett unikt namn."});}
            return Results.Ok(Dto(loan));
        }).RequireRateLimiting("profile-update");
        api.MapPut("/{id:guid}/archive",async(Guid id,ArchiveInput input,HttpContext http,TaxoraDb db,IAntiforgery csrf,CancellationToken ct)=>
        {
            var owner=await Owner(http,db,ct);
            if(owner is null)return Results.StatusCode(403);
            http.Response.Headers.CacheControl="no-store";
            if(!await csrf.IsRequestValidAsync(http)||!input.Confirmed)return Results.BadRequest();
            var target=db.BusinessLoans.Where(l=>l.Id==id&&l.OrganizationId==owner.Value.Organization);
            var loan=await target.AsNoTracking().SingleOrDefaultAsync(ct);
            if(loan is null)return Results.NotFound();
            if(loan.Revision!=input.Revision||loan.ArchivedAt!=null)return Results.Conflict(new {message="Lånet har ändrats. Uppdatera listan."});
            var next=Guid.NewGuid();var now=DateTimeOffset.UtcNow;
            var count=await target.Where(l=>l.Revision==input.Revision&&l.ArchivedAt==null)
                .ExecuteUpdateAsync(s=>s.SetProperty(l=>l.ArchivedAt,now).SetProperty(l=>l.Revision,next),ct);
            if(count!=1)return Results.Conflict();
            loan.ArchivedAt=now;loan.Revision=next;
            return Results.Ok(Dto(loan));
        }).RequireRateLimiting("profile-update");
    }
}
