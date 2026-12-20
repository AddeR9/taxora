using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Data;

namespace Taxora.Api.Admin;

internal static class SharedExpenseEndpoints
{
    internal sealed record PublishInput(string Candidate,string Label,string Phrase,bool Anonymized);
    internal static void Map(RouteGroupBuilder group)
    {
        var patterns=group.MapGroup("/expense-patterns");
        patterns.AddEndpointFilter(async (context,next) =>
            context.HttpContext.RequestServices.GetRequiredService<IConfiguration>().GetValue<bool>("AccountingAI:ExpenseDiscovery") &&
            context.HttpContext.RequestServices.GetRequiredService<IConfiguration>()
                .GetValue<bool>("AccountingAI:SharedExpensePatterns") ? await next(context) : Results.NotFound());
        patterns.MapGet("",async (TaxoraDb db,CancellationToken ct) =>
        {
            var candidates=await db.Database.SqlQueryRaw<SharedExpensePatterns.Nomination>("""
                SELECT "Candidate","Companies" FROM "ExpensePatternNominations"
                ORDER BY "Companies" DESC,"Candidate" LIMIT 100
                """).ToListAsync(ct);
            var active=await db.Database.SqlQueryRaw<SharedExpensePatterns.Pattern>("""
                SELECT "Id","Label","Phrase" FROM "ReviewedExpensePatterns"
                WHERE "RevokedAt" IS NULL ORDER BY "Label","Phrase"
                """).ToListAsync(ct);
            return Results.Ok(new {candidates,active});
        });
        patterns.MapPost("",async (PublishInput input,HttpContext http,IAntiforgery csrf,TaxoraDb db,CancellationToken ct) =>
        {
            if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier),out var actor) ||
                !await csrf.IsRequestValidAsync(http) || !input.Anonymized) return Results.BadRequest();
            return await SharedExpensePatterns.Publish(db,actor,input.Candidate,input.Label,input.Phrase,ct)
                ? Results.NoContent() : Results.Conflict();
        });
        patterns.MapDelete("/{id:guid}",async (Guid id,HttpContext http,IAntiforgery csrf,TaxoraDb db,CancellationToken ct) =>
        {
            if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier),out var actor) ||
                !await csrf.IsRequestValidAsync(http)) return Results.BadRequest();
            return await SharedExpensePatterns.Revoke(db,actor,id,ct) ? Results.NoContent() : Results.Conflict();
        });
    }
}
