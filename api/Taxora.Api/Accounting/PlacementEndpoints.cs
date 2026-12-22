using Microsoft.AspNetCore.Antiforgery;
using Taxora.Api.Data;

namespace Taxora.Api.Accounting;

// Customer decisions on learned placements. A linked agency decides instead of the customer.
public static class PlacementEndpoints
{
    public sealed record DecisionInput(Guid ProposalId, Guid Revision, string? Payment, bool Confirmed);
    public sealed record AcceptAllInput(bool Confirmed);

    private static IResult Result(LearnedPlacementStore.Decision decision) => decision switch
    {
        LearnedPlacementStore.Decision.Accepted => Results.Ok(new { message = "Underlaget är godkänt." }),
        LearnedPlacementStore.Decision.Rejected => Results.Ok(new { message = "Tack! Taxora tittar på underlaget och återkommer." }),
        LearnedPlacementStore.Decision.PaymentAnswerRequired =>
            Results.BadRequest(new { code = "payment_answer_required", message = "Svara först på hur underlaget betalades." }),
        LearnedPlacementStore.Decision.AgencyDecides =>
            Results.Conflict(new { code = "agency_decides", message = "Din redovisningsbyrå godkänner dina underlag." }),
        LearnedPlacementStore.Decision.NoLongerValid =>
            Results.Conflict(new { code = "proposal_outdated", message = "Förslaget gäller inte längre. Taxora tittar på underlaget igen." }),
        _ => Results.Conflict(new { code = "stale_revision", message = "Underlaget har ändrats. Uppdatera listan." })
    };

    public static void MapPlacementEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/accounting-documents").RequireAuthorization();
        api.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            if (!http.RequestServices.GetRequiredService<IConfiguration>().GetValue<bool>(LearnedPlacementStore.Flag))
                return Results.NotFound();
            if (!await http.RequestServices.GetRequiredService<IAntiforgery>().IsRequestValidAsync(http))
                return Results.BadRequest(new { message = "Sidan behöver uppdateras. Försök igen." });
            http.Response.Headers.CacheControl = "no-store";
            return await next(context);
        });

        api.MapPost("/{id:guid}/placement/accept", async (Guid id, DecisionInput input, HttpContext http,
            TaxoraDb db, CancellationToken ct) =>
        {
            if (!input.Confirmed || input.Payment is not (null or "business" or "private")) return Results.BadRequest();
            var owner = await AccountingDocumentEndpoints.Owner(http, db, ct);
            if (owner is null) return Results.Forbid();
            return Result(await LearnedPlacementStore.Accept(db, owner.Value.Organization, owner.Value.User, id,
                input.ProposalId, input.Revision, input.Payment, ct));
        });

        api.MapPost("/{id:guid}/placement/reject", async (Guid id, DecisionInput input, HttpContext http,
            TaxoraDb db, CancellationToken ct) =>
        {
            if (!input.Confirmed) return Results.BadRequest();
            var owner = await AccountingDocumentEndpoints.Owner(http, db, ct);
            if (owner is null) return Results.Forbid();
            return Result(await LearnedPlacementStore.Reject(db, owner.Value.Organization, owner.Value.User, id,
                input.ProposalId, input.Revision, ct));
        });

        api.MapPost("/placements/accept-all", async (AcceptAllInput input, HttpContext http, TaxoraDb db, CancellationToken ct) =>
        {
            if (!input.Confirmed) return Results.BadRequest();
            var owner = await AccountingDocumentEndpoints.Owner(http, db, ct);
            if (owner is null) return Results.Forbid();
            if (await LearnedPlacementStore.HasAgency(db, owner.Value.Organization, ct))
                return Result(LearnedPlacementStore.Decision.AgencyDecides);
            var count = await LearnedPlacementStore.AcceptAll(db, owner.Value.Organization, owner.Value.User, ct);
            return Results.Ok(new { count, message = count == 1 ? "1 underlag är godkänt." : $"{count} underlag är godkända." });
        });
    }
}
