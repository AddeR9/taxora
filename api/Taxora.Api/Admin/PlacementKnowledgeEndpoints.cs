using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Taxora.Api.Accounting;
using Taxora.Api.Data;
using Taxora.Domain.Accounting;

namespace Taxora.Api.Admin;

// The parent admin group already requires an MFA session; these routes are superadmin-only.
public static class PlacementKnowledgeEndpoints
{
    public sealed record RevokeInput(int Version, bool Confirmed, string? Reason);
    public sealed record DecideInput(bool Approve, bool Confirmed);

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/placement-knowledge", async (IConfiguration config, TaxoraDb db, CancellationToken ct) =>
        {
            if (!AdminEndpoints.PlacementEnabled(config)) return Results.NotFound();
            var rows = await LearnedPlacementStore.Health(db, ct);
            var suggestions = await LearnedPlacementStore.Suggestions(db, ct);
            return Results.Ok(new
            {
                flagThreshold = PlacementKnowledgeHealth.FlagAfterRejectingOrganizations,
                categoryLabels = ExpenseCategoryPolicy.ManualLabels,
                suggestions = suggestions.Select(s => new { s.Id, s.Agency, s.DocumentId, s.Label, s.Phrase, s.Category,
                    s.ExpenseAccount, vat = s.Vat == (short)PlacementVat.Deductible ? "deductible" : "not_deductible", s.SuggestedAt }),
                items = rows.Select(r => new
                {
                    r.Id, r.Version, r.Label, r.Phrase, r.Category, r.ExpenseAccount,
                    vat = r.Vat == (short)PlacementVat.Deductible ? "deductible" : "not_deductible",
                    r.ApprovedAt, r.RevokedAt, r.RevokeReason, r.Proposals, r.Accepted, r.Rejected, r.Open,
                    r.Organizations, r.RejectingOrganizations,
                    needsReview = PlacementKnowledgeHealth.NeedsReview(new(r.Proposals, r.Accepted, r.Rejected, r.Open,
                        r.Organizations, r.RejectingOrganizations), r.RevokedAt is null)
                })
            });
        });

        group.MapPost("/placement-knowledge/{id:guid}/revoke", async (Guid id, RevokeInput input, HttpContext http,
            IAntiforgery csrf, IConfiguration config, TaxoraDb db, ILoggerFactory loggerFactory, CancellationToken ct) =>
        {
            if (!AdminEndpoints.PlacementEnabled(config)) return Results.NotFound();
            if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor)) return Results.Unauthorized();
            if (await AdminSession.ActiveRole(http, actor, config) != "superadmin") return Results.StatusCode(403);
            var reason = input.Reason?.Trim();
            if (!await csrf.IsRequestValidAsync(http) || !input.Confirmed || input.Version < 1 ||
                reason?.Length > 500 || reason?.Any(char.IsControl) == true)
                return Results.BadRequest(new { message = "Bekräfta återkallelsen." });
            var (result, returned) = await LearnedPlacementStore.Revoke(db, id, input.Version, actor,
                string.IsNullOrEmpty(reason) ? null : reason, ct);
            loggerFactory.CreateLogger("Taxora.Admin.PlacementKnowledge")
                .LogInformation("Placement knowledge revoke: actor={ActorId}, knowledge={KnowledgeId}, result={Result}", actor, id, result);
            return result switch
            {
                LearnedPlacementStore.Revocation.Revoked => Results.Ok(new { returned,
                    message = returned == 0 ? "Kunskapen är återkallad. Inga väntande förslag påverkades."
                        : $"Kunskapen är återkallad. {returned} väntande förslag har flyttats till adminkön." }),
                LearnedPlacementStore.Revocation.NotFound => Results.NotFound(),
                _ => Results.Conflict(new { message = "Kunskapen har ändrats eller är redan återkallad. Uppdatera listan." })
            };
        });

        group.MapPost("/placement-suggestions/{id:guid}/decide", async (Guid id, DecideInput input, HttpContext http,
            IAntiforgery csrf, IConfiguration config, TaxoraDb db, ILoggerFactory loggerFactory, CancellationToken ct) =>
        {
            if (!AdminEndpoints.PlacementEnabled(config)) return Results.NotFound();
            if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor)) return Results.Unauthorized();
            if (await AdminSession.ActiveRole(http, actor, config) != "superadmin") return Results.StatusCode(403);
            if (!await csrf.IsRequestValidAsync(http) || !input.Confirmed) return Results.BadRequest(new { message = "Bekräfta beslutet." });
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var (result, knowledge) = await LearnedPlacementStore.Decide(db, id, input.Approve, actor,
                phrase => ExpenseMemory.Embed(phrase, http.RequestServices, ct), ct);
            if (result is LearnedPlacementStore.SuggestionDecision.Approved or LearnedPlacementStore.SuggestionDecision.Rejected)
                await tx.CommitAsync(ct);
            loggerFactory.CreateLogger("Taxora.Admin.PlacementKnowledge")
                .LogInformation("Placement suggestion decided: actor={ActorId}, suggestion={SuggestionId}, result={Result}", actor, id, result);
            return result switch
            {
                LearnedPlacementStore.SuggestionDecision.Approved => Results.Ok(new { message = $"Förslaget är godkänt. Taxora känner nu igen \"{knowledge!.Label}\"." }),
                LearnedPlacementStore.SuggestionDecision.Rejected => Results.Ok(new { message = "Förslaget är avvisat." }),
                LearnedPlacementStore.SuggestionDecision.PhraseConflict => Results.Conflict(new { message = $"Sökfrasen används redan för \"{knowledge!.Label}\" med en annan placering. Avvisa förslaget eller återkalla den befintliga kunskapen." }),
                LearnedPlacementStore.SuggestionDecision.Invalid => Results.Conflict(new { message = "Förslaget uppfyller inte reglerna för kunskap. Avvisa det." }),
                _ => Results.NotFound()
            };
        });
    }
}
