using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Data;

namespace Taxora.Api.Admin;

internal static class AdminMerchantKnowledge
{
    public sealed record Input(string? Alias,string? Category,int ExpectedVersion,bool Active,bool Confirmed);
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/merchant-knowledge", async (TaxoraDb db,CancellationToken ct) =>
            Results.Ok(new { items = await SharedMerchantKnowledge.Latest(db,ct),
                builtIn = BankMerchantKnowledge.Business.Select(x=>new { alias=x.Alias,category=x.Category }) }));
        group.MapGet("/merchant-knowledge/history", async (string alias,TaxoraDb db,CancellationToken ct) =>
        {
            var key = BankMerchantRules.PublicAlias(alias);
            if(key is null) return Results.BadRequest();
            return Results.Ok(await db.Database.SqlQuery<SharedMerchantVersion>($"""
                SELECT "Alias","Category","Version","Active","ActorId","CreatedAt"
                FROM "SharedMerchantVersions" WHERE "Alias"={key} ORDER BY "Version" DESC
                """).ToListAsync(ct));
        });
        group.MapPost("/merchant-knowledge", async (Input input,HttpContext http,IAntiforgery csrf,TaxoraDb db,CancellationToken ct) =>
        {
            if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier),out var actor)) return Results.Unauthorized();
            if (!input.Confirmed || !await csrf.IsRequestValidAsync(http)) return Results.BadRequest(new {message="Bekräfta regeln och försök igen."});
            var alias=BankMerchantRules.PublicAlias(input.Alias);
            if(alias is null || !BankMerchantRules.PublicCategory(input.Category) || input.ExpectedVersion<0 || input.ExpectedVersion==int.MaxValue)
                return Results.BadRequest(new {message="Ange ett offentligt, entydigt leverantörsnamn och en giltig kategori. Befintliga grundregler kan inte ändras här."});
            var current=(await SharedMerchantKnowledge.Latest(db,ct)).SingleOrDefault(x=>x.Alias==alias);
            if ((current?.Version??0)!=input.ExpectedVersion) return Results.Conflict(new {message="Regeln har ändrats. Uppdatera listan."});
            if (!input.Active && (current is null || !current.Active || current.Category!=input.Category))
                return Results.BadRequest(new {message="Endast en aktiv regel kan återkallas."});
            var version=input.ExpectedVersion+1;
            var count=await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "SharedMerchantVersions" ("Alias","Category","Version","Active","ActorId")
                VALUES ({alias},{input.Category},{version},{input.Active},{actor})
                ON CONFLICT ("Alias","Version") DO NOTHING
                """,ct);
            return count==1 ? Results.Ok(new {version}) : Results.Conflict(new {message="Regeln har ändrats. Uppdatera listan."});
        }).RequireRateLimiting("profile-update");
    }
}
