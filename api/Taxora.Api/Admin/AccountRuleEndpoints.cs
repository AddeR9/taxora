using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Data;

namespace Taxora.Api.Admin;

internal static class AccountRuleEndpoints
{
    internal sealed record Choice(Guid? Previous, bool Enabled);

    internal static void Map(RouteGroupBuilder group, WebApplication app)
    {
        if (!app.Configuration.GetValue<bool>(AccountRuleStore.Flag)) return;
        group.MapGet("/account-rules", (TaxoraDb db, CancellationToken ct) => AccountRuleStore.Rows(db,ct));
        group.MapPost("/account-rules", async Task<IResult> (AccountRuleStore.ActionInput input,
            TaxoraDb db, HttpContext http, IAntiforgery csrf, CancellationToken ct) =>
        {
            if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier),out var actor) ||
                !await csrf.IsRequestValidAsync(http)) return Results.BadRequest();
            return await AccountRuleStore.Change(db,actor,input,ct) ? Results.NoContent() : Results.Conflict();
        }).RequireRateLimiting("profile-update");

        const string route = "/api/account-rule-consent";
        app.MapGet(route, (TaxoraDb db,HttpContext http,CancellationToken ct) =>
            Consent(db,http,null,ct)).RequireAuthorization();
        app.MapPut(route, async Task<IResult> (Choice choice,TaxoraDb db,HttpContext http,
            IAntiforgery csrf,CancellationToken ct) =>
        {
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest();
            return await Consent(db,http,choice,ct);
        }).RequireAuthorization().RequireRateLimiting("profile-update");
    }

    private static async Task<IResult> Consent(TaxoraDb db,HttpContext http,Choice? choice,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="no-store";
        if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier),out var actor))
            return Results.Unauthorized();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var memberships=await db.OrganizationMembers.AsNoTracking().Where(m=>m.UserId==actor).Take(2).ToListAsync(ct);
        if (memberships.Count!=1 || memberships[0].Role!="owner") return Results.StatusCode(403);
        var org=memberships[0].OrganizationId;
        if (choice!=null)
            await db.Database.ExecuteSqlInterpolatedAsync($"""SELECT "Id" FROM "Organizations" WHERE "Id"={org} FOR UPDATE""",ct);
        var latest=await AccountRuleStore.Latest(db,org,ct);
        if (choice!=null)
        {
            if (choice.Previous!=latest?.Id) return Results.Conflict();
            latest=new(Guid.NewGuid(),choice.Enabled);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "AccountRuleConsent" ("Id","Org","Enabled","By")
                VALUES ({latest.Id},{org},{latest.Enabled},{actor})
                """,ct);
        }
        await tx.CommitAsync(ct);
        return Results.Ok(new { id=latest?.Id, enabled=latest?.Enabled ?? false });
    }
}
