using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Data;
using Taxora.Domain.Accounting;
using Taxora.Infrastructure.Persistence.Accounting;
using static Taxora.Api.Accounting.ManualPostingWriter;

namespace Taxora.Api.Admin;

// Superadmin completes a document Taxora could not handle. The document is done at once and the customer is told.
public static class AdminManualPosting
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    internal static bool CanPost(AccountingDocument d, PostingHint? h) => ManualPostingWriter.CanPost(d, h);

    public static void Map(RouteGroupBuilder group)
    {
        group.MapPost("/documents/{id:guid}/manual-posting", async (Guid id, Input input, HttpContext http,
            IAntiforgery csrf, IConfiguration config, TaxoraDb db, ILoggerFactory loggerFactory, CancellationToken ct) =>
        {
            if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor))
                return Results.Unauthorized();
            if (await AdminSession.ActiveRole(http, actor, config) != "superadmin") return Results.StatusCode(403);
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest();
            var (valid, error) = Validate(input);
            if (valid is null) return Results.BadRequest(new { message = error });
            PlacementKnowledge? knowledge = null;
            if (input.Learn is { } learn)
            {
                if (!AdminEndpoints.PlacementEnabled(config))
                    return Results.BadRequest(new { message = "Inlärning är inte aktiverad." });
                knowledge = Knowledge(valid, learn, actor);
                if (knowledge is null)
                    return Results.BadRequest(new { message = "Bara kostnader kan sparas som regel. Benämning och sökfras får bara innehålla bokstäver, utan namn, nummer eller adresser." });
            }
            var doc = await db.AccountingDocuments.AsNoTracking().SingleOrDefaultAsync(d => d.Id == id && d.Revision == input.Revision, ct);
            if (doc is null || !CanPost(doc, DocumentAssessment.ReadHint(doc)))
                return Results.Conflict(new { message = "Underlaget har ändrats eller kan inte konteras här. Uppdatera." });
            // Only the admin-written phrase is embedded, never text from the original.
            var (space, vector) = knowledge is null ? (null, null) : await ExpenseMemory.Embed(knowledge.Phrase, http.RequestServices, ct);

            var now = DateTimeOffset.UtcNow;
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var done = await Complete(db, db.AccountingDocuments.Where(d => d.Status == "needs_review" && d.ReviewedAt == null),
                doc, valid, input, actor, null, "admin_manual", knowledge?.Id, now, ct);
            if (done is null) return Results.Conflict(new { message = "Underlaget ändrades samtidigt. Uppdatera." });
            if (done.Verification.Result == DocumentVerificationWriter.Result.PeriodLocked)
                return Results.Conflict(new { message = PeriodLockedText });
            var before = JsonSerializer.Serialize(new { doc.Revision, doc.Kind, doc.Period, doc.DocumentDate, doc.Supplier,
                doc.Currency, doc.GrossAmount, doc.VatAmount, doc.AnalysisState, doc.PostingHintState, doc.PostingHintsJson, doc.Status }, JsonOptions);
            var after = JsonSerializer.Serialize(new { done.Revision, valid.Kind, valid.Period, DocumentDate = valid.Date,
                valid.Supplier, Currency = "SEK", GrossAmount = valid.Gross, VatAmount = valid.Vat, AnalysisState = "sorted",
                PostingHintState = "done", PostingHintsJson = done.Hint, Status = "reviewed", PostingJson = done.Posting }, JsonOptions);
            var note = valid.Reason is null ? "Manuellt konterat av Taxora" : "Manuellt konterat: " + valid.Reason;
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "AdminDocumentCorrections" ("Id","DocumentId","ActorId","CreatedAt","PreviousRevision","NextRevision","BeforeJson","AfterJson","Reason")
                VALUES ({Guid.NewGuid()},{id},{actor},{now},{input.Revision},{done.Revision},{before},{after},{note})
                """, ct);
            PlacementKnowledge? learned = null;
            if (knowledge is not null)
            {
                var (stored, conflict) = await LearnedPlacementStore.Remember(db, knowledge, id, space, vector, ct);
                if (conflict)
                    return Results.Conflict(new { message = $"Sökfrasen används redan för \"{stored.Label}\" med en annan kontering. Välj en annan sökfras." });
                learned = stored;
            }
            await Notify(http, db, doc, $"Ditt underlag från {valid.Supplier} är kontrollerat och klart. Du behöver inte göra något.", ct);
            await tx.CommitAsync(ct);
            loggerFactory.CreateLogger("Taxora.Admin.ManualPosting").LogInformation(
                "Admin posted document manually: actor={ActorId}, document={DocumentId}, template={Template}, knowledge={KnowledgeId}",
                actor, id, input.Template, learned?.Id);
            return Results.Ok(new { message = (learned is null
                ? "Underlaget är konterat och klart. Kunden har fått en notis."
                : $"Underlaget är konterat och klart. Kunden har fått en notis och Taxora känner nu igen \"{learned.Label}\".")
                + VerificationText(done.Verification) });
        }).RequireRateLimiting("profile-update");
    }
}
