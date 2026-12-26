using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Taxora.Api.Data;
using static Taxora.Infrastructure.Persistence.Documents.AgencyDocumentQueries;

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
        LearnedPlacementStore.Decision.Forbidden => Results.StatusCode(StatusCodes.Status403Forbidden),
        LearnedPlacementStore.Decision.PeriodLocked =>
            Results.Conflict(new { code = "period_locked", message = ManualPostingWriter.PeriodLockedText }),
        _ => Results.Conflict(new { code = "stale_revision", message = "Underlaget har ändrats. Uppdatera listan." })
    };

    public static void MapPlacementEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/accounting-documents").RequireAuthorization();
        api.AddEndpointFilter(Guard);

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

        // A linked agency's owner/admin decides for its client; access is rechecked inside each decision.
        var agency = app.MapGroup("/api/agencies/organizations/{org:guid}/documents").RequireAuthorization();
        agency.AddEndpointFilter(Guard);
        static Guid? UserId(HttpContext http) =>
            Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

        agency.MapPost("/{id:guid}/placement/accept", async (Guid org, Guid id, DecisionInput input, HttpContext http,
            TaxoraDb db, CancellationToken ct) =>
        {
            if (!input.Confirmed || input.Payment is not (null or "business" or "private")) return Results.BadRequest();
            if (UserId(http) is not Guid uid) return Results.Unauthorized();
            if (await WriterAgency(db, uid, org, ct) is not Guid writer) return Results.StatusCode(StatusCodes.Status403Forbidden);
            return Result(await LearnedPlacementStore.Accept(db, org, uid, id, input.ProposalId, input.Revision,
                input.Payment, ct, writer));
        });

        agency.MapPost("/{id:guid}/placement/reject", async (Guid org, Guid id, DecisionInput input, HttpContext http,
            TaxoraDb db, CancellationToken ct) =>
        {
            if (!input.Confirmed) return Results.BadRequest();
            if (UserId(http) is not Guid uid) return Results.Unauthorized();
            if (await WriterAgency(db, uid, org, ct) is not Guid writer) return Results.StatusCode(StatusCodes.Status403Forbidden);
            return Result(await LearnedPlacementStore.Reject(db, org, uid, id, input.ProposalId, input.Revision, ct, writer));
        });

        agency.MapPost("/placements/accept-all", async (Guid org, AcceptAllInput input, HttpContext http,
            TaxoraDb db, CancellationToken ct) =>
        {
            if (!input.Confirmed) return Results.BadRequest();
            if (UserId(http) is not Guid uid) return Results.Unauthorized();
            if (await WriterAgency(db, uid, org, ct) is not Guid writer) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var count = await LearnedPlacementStore.AcceptAll(db, org, uid, ct, writer);
            return Results.Ok(new { count, message = count == 1 ? "1 placering är godkänd." : $"{count} placeringar är godkända." });
        });
    }

    private static async ValueTask<object?> Guard(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        if (!http.RequestServices.GetRequiredService<IConfiguration>().GetValue<bool>(LearnedPlacementStore.Flag))
            return Results.NotFound();
        if (!await http.RequestServices.GetRequiredService<IAntiforgery>().IsRequestValidAsync(http))
            return Results.BadRequest(new { message = "Sidan behöver uppdateras. Försök igen." });
        http.Response.Headers.CacheControl = "no-store";
        return await next(context);
    }
}
