using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Data;

namespace Taxora.Api.Admin;

// The parent filter permits superadmins only. Group within each organization, never across tenants.
internal static class ExpenseDiscoveryEndpoints
{
    internal sealed record Review(Guid Revision,string? Name,bool Dismiss);
    internal sealed record AliasInput(Guid Alias, Guid Target);
    internal static void Map(RouteGroupBuilder group)
    {
        var aliases=group.MapGroup("/expense-discovery/{org:guid}/aliases");
        aliases.AddEndpointFilter(async (context,next) =>
            context.HttpContext.RequestServices.GetRequiredService<IConfiguration>()
                .GetValue<bool>("AccountingAI:ExpenseDiscovery") ? await next(context) : Results.NotFound());
        aliases.MapGet("",async (Guid org,TaxoraDb db,CancellationToken ct) =>
            Results.Ok(new { types=await ExpenseAliases.Types(db,org,ct),links=await ExpenseAliases.Active(db,org,ct) }));
        aliases.MapPost("",async (Guid org,AliasInput input,TaxoraDb db,HttpContext http,IAntiforgery csrf,CancellationToken ct) =>
        {
            if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier),out var actor) ||
                !await csrf.IsRequestValidAsync(http)) return Results.BadRequest();
            return await ExpenseAliases.Merge(db,org,input.Alias,input.Target,actor,ct)
                ? Results.NoContent() : Results.Conflict();
        });
        aliases.MapDelete("/{link:guid}",async (Guid org,Guid link,TaxoraDb db,HttpContext http,IAntiforgery csrf,CancellationToken ct) =>
        {
            if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier),out var actor) ||
                !await csrf.IsRequestValidAsync(http)) return Results.BadRequest();
            return await ExpenseAliases.Undo(db,org,link,actor,ct)
                ? Results.NoContent() : Results.Conflict();
        });
        group.MapGet("/expense-discovery",async (TaxoraDb db,IConfiguration config,int? page,CancellationToken ct) =>
        {
            if (!config.GetValue<bool>("AccountingAI:ExpenseDiscovery")) return Results.NotFound();
            var index = Math.Clamp(page ?? 1,1,10000);
            var results = await (from d in ExpenseMemory.Editable(db).AsNoTracking()
                join o in db.Organizations on d.OrganizationId equals o.Id
                orderby d.CreatedAt descending,d.Id
                select new {doc=d,organization=o.DisplayName}).Skip((index-1)*100).Take(101).ToListAsync(ct);
            var rows = results.Take(100).Select(x => new { x.doc,x.organization,data=ExpenseMemory.Read(x.doc.PostingHintsJson) })
                .Where(x => x.data != null).ToList();
            var comparisons = rows.Where(x => x.data!.Decision.State == "matched" && x.data.History.Length > 0)
                .Select(x => x.data!).ToArray();
            var pending = rows.Where(x => x.data!.History.Length == 0).ToList();
            var groups = new List<object>();
            while (pending.Count > 0)
            {
                var seed = pending[0];
                var a = seed.data!;
                var cluster = pending.Where(x => x.doc.OrganizationId == seed.doc.OrganizationId &&
                    (x.doc.Id == seed.doc.Id || Similar(a,x.data!))).ToList();
                foreach (var row in cluster) pending.Remove(row);
                groups.Add(new {
                    seed.organization, count=cluster.Count,
                    items=cluster.Select(x => new { x.doc.Id,x.doc.Revision,x.doc.FileName,
                        proposal=ExpenseMemory.View(x.doc), x.data!.Model,x.data.Version,
                        candidates=x.data.Decision.Candidates.Select(h=>new {h.Type.Name,h.Score,h.Source,h.Scope}) })
                });
            }
            var spaces = await ExpenseMemory.ActiveSpaceCounts(db,ct);
            return Results.Ok(new { groups, organizations=rows.Select(x=>new {id=x.doc.OrganizationId,name=x.organization}).Distinct(),
                currentSpace=ExpenseMemory.CurrentSpace(config), spaces,
                sharing=config.GetValue<bool>("AccountingAI:SharedExpensePatterns"),
                compared=comparisons.Length,
                retained=comparisons.Count(x=>x.Current != null && x.Current.Id==x.Decision.Candidates.FirstOrDefault()?.Type.Id),
                hasNext=results.Count>100, total=rows.Count,
                reviewed=rows.Count(x=>x.data!.History.Length>0),
                matched=rows.Count(x=>x.data!.Decision.State=="matched") });
        });

        group.MapPut("/expense-discovery/{id:guid}",async (Guid id,Review input,TaxoraDb db,
            HttpContext http,IAntiforgery csrf,CancellationToken ct) =>
        {
            if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier),out var actor) ||
                !await csrf.IsRequestValidAsync(http) || (!input.Dismiss && input.Name == null)) return Results.BadRequest();
            if (!http.RequestServices.GetRequiredService<IConfiguration>().GetValue<bool>("AccountingAI:ExpenseDiscovery"))
                return Results.NotFound();
            var doc=await ExpenseMemory.Save(db,ExpenseMemory.Editable(db).Where(d => d.Id==id && d.Revision==input.Revision),
                actor,"admin",input.Dismiss ? null : input.Name,ct);
            return doc == null ? Results.Conflict() : Results.NoContent();
        }).RequireRateLimiting("profile-update");
    }

    private static bool Similar(ExpenseDiscovery a,ExpenseDiscovery b) =>
        a.Observation.Description != null && a.Decision.State == b.Decision.State &&
        (string.Equals(a.Observation.Description,b.Observation.Description,StringComparison.OrdinalIgnoreCase) ||
        (a.Space != null && a.Space==b.Space && ExpenseDiscovery.Cosine(a.Vector,b.Vector)>=.86));
}
