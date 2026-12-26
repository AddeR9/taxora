using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Data;
using Taxora.Domain.Accounting;
using Taxora.Infrastructure.Persistence.Accounting;
using static Taxora.Api.Accounting.ManualPostingWriter;
using static Taxora.Infrastructure.Persistence.Documents.AgencyDocumentQueries;

namespace Taxora.Api.Agencies;

// Same manual posting as Taxora admin. An agency can only suggest shared knowledge; Taxora approves it.
public static class AgencyManualPosting
{
    public static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api/agencies/organizations/{org:guid}/documents").RequireAuthorization();

        api.MapGet("/manual-posting-options", async (Guid org, HttpContext http, IConfiguration config, TaxoraDb db, CancellationToken ct) =>
        {
            if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid)) return Results.Unauthorized();
            if (await WriterAgency(db, uid, org, ct) is null) return Results.Forbid();
            return Results.Ok(new { categories = Categories(), suggestEnabled = config.GetValue<bool>(LearnedPlacementStore.Flag) });
        });

        api.MapPost("/{id:guid}/confirm-payment", async (Guid org, Guid id, PaymentConfirmation.Input input, HttpContext http,
            IAntiforgery csrf, TaxoraDb db, CancellationToken ct) =>
        {
            if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid)) return Results.Unauthorized();
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest();
            if (await WriterAgency(db, uid, org, ct) is not Guid agency) return Results.Forbid();
            return PaymentConfirmation.Response(await PaymentConfirmation.ConfirmAsync(db, WriterScope(db, uid, org, agency), id, input,
                uid, agency, DateTimeOffset.UtcNow, ct));
        }).RequireRateLimiting("profile-update");

        api.MapPost("/{id:guid}/manual-posting", async (Guid org, Guid id, Input input, HttpContext http,
            IAntiforgery csrf, IConfiguration config, TaxoraDb db, ILoggerFactory loggerFactory, CancellationToken ct) =>
        {
            if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid)) return Results.Unauthorized();
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest();
            if (await WriterAgency(db, uid, org, ct) is not Guid agency) return Results.Forbid();
            var (valid, error) = Validate(input);
            if (valid is null) return Results.BadRequest(new { message = error });
            PlacementKnowledge? suggestion = null;
            if (input.Learn is { } learn)
            {
                if (!config.GetValue<bool>(LearnedPlacementStore.Flag))
                    return Results.BadRequest(new { message = "Förslag till Taxora är inte aktiverat." });
                suggestion = Knowledge(valid, learn, uid);
                if (suggestion is null)
                    return Results.BadRequest(new { message = "Bara kostnader kan föreslås som regel. Benämning och sökfras får bara innehålla bokstäver, utan namn, nummer eller adresser." });
            }
            var scope = WriterScope(db, uid, org, agency);
            var doc = await scope.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id && d.Revision == input.Revision, ct);
            if (doc is null || !CanPost(doc, DocumentAssessment.ReadHint(doc), allowReviewed: true))
                return Results.Conflict(new { message = "Underlaget har ändrats eller kan inte konteras här. Uppdatera listan." });

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var done = await Complete(db, scope, doc, valid, input, uid, agency, "agency_manual", null, DateTimeOffset.UtcNow, ct);
            if (done is null) return Results.Conflict(new { message = "Underlaget ändrades samtidigt. Uppdatera listan." });
            if (done.Verification.Result == DocumentVerificationWriter.Result.PeriodLocked)
                return Results.Conflict(new { message = PeriodLockedText });
            if (suggestion is not null) await LearnedPlacementStore.Suggest(db, suggestion, agency, id, ct);
            await Notify(http, db, doc, $"Din redovisningsbyrå har kontrollerat ditt underlag från {valid.Supplier}. Det är klart och du behöver inte göra något.", ct);
            await tx.CommitAsync(ct);
            loggerFactory.CreateLogger("Taxora.Agency.ManualPosting").LogInformation(
                "Agency posted document manually: actor={ActorId}, agency={AgencyId}, document={DocumentId}, template={Template}, suggested={Suggested}",
                uid, agency, id, input.Template, suggestion is not null);
            return Results.Ok(new { message = (suggestion is null
                ? "Underlaget är konterat och klart. Kunden har fått en notis."
                : "Underlaget är konterat och klart. Kunden har fått en notis och regeln är skickad till Taxora för godkännande.")
                + VerificationText(done.Verification) });
        }).RequireRateLimiting("profile-update");
    }
}
