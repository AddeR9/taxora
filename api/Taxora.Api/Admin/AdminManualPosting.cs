using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Data;
using Taxora.Api.Notifications;
using Taxora.Domain.Accounting;

namespace Taxora.Api.Admin;

// Superadmin completes a document Taxora could not handle. The document is done at once and the customer is told.
public static class AdminManualPosting
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public sealed record Input(Guid Revision, bool Confirmed, string? Kind, string? Supplier, DateOnly? DocumentDate,
        string? Month, decimal? GrossAmount, decimal? VatAmount, string? Template, string? Category, bool DeductVat,
        string? PaymentAccount, string? LoanAccount, decimal? Principal, decimal? Interest, decimal? Fees,
        string? Reason, LearnInput? Learn = null);
    public sealed record LearnInput(string? Label, string? Phrase);

    // Any open customer document, including special review. Owner splits and lease decisions stay protected.
    internal static bool CanPost(AccountingDocument d, PostingHint? h) =>
        d.ExcludedAt == null && d.Status == "needs_review" && d.PostingJson == null && d.ReviewedAt == null &&
        d.IncomeStatementJson == null && (d.Currency is null or "SEK") &&
        d.AnalysisState is not ("manual_akarnet" or "income_review" or "queued" or "processing") &&
        d.PostingHintState is not ("queued" or "processing") &&
        h?.Allocation is null && h?.LeaseConfirmation is null && h?.IsTestDocument != true;

    // Categories admin can post to; the account always follows the category.
    internal static object[] Categories() => ExpenseCategoryPolicy.ManualLabels
        .Where(c => c.Key != "vehicle_lease" && ExpenseCategoryPolicy.SuggestedAccount(c.Key) is not null)
        .Select(c => (object)new { id = c.Key, label = c.Value, account = ExpenseCategoryPolicy.SuggestedAccount(c.Key),
            noVat = PlacementKnowledge.HasNoVat(c.Key) }).ToArray();

    private static readonly Dictionary<string, string> Errors = new(StringComparer.Ordinal)
    {
        ["invalid_amounts"] = "Kontrollera belopp och moms.",
        ["invalid_payment_account"] = "Välj hur underlaget betalades.",
        ["invalid_category"] = "Välj en kostnadstyp med konto.",
        ["unexpected_vat"] = "Den här typen har ingen moms. Ange moms 0 och dra inte av moms.",
        ["invalid_loan_account"] = "Välj lånekonto.",
        ["invalid_split"] = "Amortering måste vara större än 0 och ränta och avgift får inte vara negativa.",
        ["split_mismatch"] = "Amortering, ränta och avgift måste tillsammans bli totalbeloppet.",
        ["unbalanced"] = "Konteringen går inte jämnt ut.",
        ["invalid_template"] = "Välj typ av kontering."
    };

    public static void Map(RouteGroupBuilder group)
    {
        group.MapPost("/documents/{id:guid}/manual-posting", async (Guid id, Input input, HttpContext http,
            IAntiforgery csrf, IConfiguration config, TaxoraDb db, ILoggerFactory loggerFactory, CancellationToken ct) =>
        {
            if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor))
                return Results.Unauthorized();
            if (await AdminSession.ActiveRole(http, actor, config) != "superadmin") return Results.StatusCode(403);
            if (!await csrf.IsRequestValidAsync(http) || !input.Confirmed)
                return Results.BadRequest(new { message = "Bekräfta att konteringen stämmer mot originalet." });
            var supplier = input.Supplier?.Trim();
            var reason = input.Reason?.Trim();
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Europe/Stockholm").DateTime);
            if (input.Kind is not ("receipt" or "invoice") || string.IsNullOrWhiteSpace(supplier) ||
                supplier.Length > 250 || supplier.Any(char.IsControl) ||
                input.DocumentDate is not DateOnly date || date > today || date.Year < today.Year - 2 ||
                !DateOnly.TryParseExact(input.Month + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var period) || period.Year < today.Year - 2 ||
                period > new DateOnly(today.Year, today.Month, 1) ||
                input.GrossAmount is not decimal gross || input.VatAmount is not decimal vat ||
                reason?.Length > 500 || reason?.Any(char.IsControl) == true)
                return Results.BadRequest(new { message = "Kontrollera dokumenttyp, leverantör, datum, period, belopp och moms." });
            var template = input.Template switch { "expense" => ManualPostingTemplate.Expense, "loan" => ManualPostingTemplate.Loan, _ => (ManualPostingTemplate)0 };
            var built = ManualPosting.Build(new(template, gross, vat, input.PaymentAccount, input.Category, input.DeductVat,
                input.LoanAccount, input.Principal ?? 0m, input.Interest ?? 0m, input.Fees ?? 0m));
            if (built.Error is not null) return Results.BadRequest(new { message = Errors.GetValueOrDefault(built.Error, "Konteringen kunde inte skapas.") });

            PlacementKnowledge? knowledge = null;
            if (input.Learn is { } learn)
            {
                if (!AdminEndpoints.PlacementEnabled(config))
                    return Results.BadRequest(new { message = "Inlärning är inte aktiverad." });
                if (template != ManualPostingTemplate.Expense)
                    return Results.BadRequest(new { message = "Bara kostnader kan sparas som regel ännu." });
                knowledge = PlacementKnowledge.Create(Guid.NewGuid(), 1, learn.Label, learn.Phrase, input.Category, built.ExpenseAccount,
                    built.DeductibleVat > 0m ? PlacementVat.Deductible : PlacementVat.NotDeductible, actor, DateTimeOffset.UtcNow);
                if (knowledge is null)
                    return Results.BadRequest(new { message = "Benämning och sökfras får bara innehålla bokstäver, utan namn, nummer eller adresser." });
            }

            var doc = await db.AccountingDocuments.AsNoTracking().SingleOrDefaultAsync(d => d.Id == id && d.Revision == input.Revision, ct);
            if (doc is null || !CanPost(doc, DocumentAssessment.ReadHint(doc)))
                return Results.Conflict(new { message = "Underlaget har ändrats eller kan inte konteras här. Uppdatera." });

            var now = DateTimeOffset.UtcNow;
            var next = Guid.NewGuid();
            var category = template == ManualPostingTemplate.Expense ? input.Category! : null;
            var hint = Hint(doc.PostingHintsJson, category, built.ExpenseAccount, input.Kind);
            var posting = JsonSerializer.Serialize(new { source = "admin_manual", ruleVersion = ManualPosting.Version,
                template = input.Template, category, expenseAccount = built.ExpenseAccount, loanAccount = input.LoanAccount,
                paymentAccount = input.PaymentAccount, deductibleVat = built.DeductibleVat, lines = built.Lines,
                approvedBy = actor, approvedAt = now, knowledgeId = knowledge?.Id }, JsonOptions);
            var before = JsonSerializer.Serialize(new { doc.Revision, doc.Kind, doc.Period, doc.DocumentDate, doc.Supplier,
                doc.Currency, doc.GrossAmount, doc.VatAmount, doc.AnalysisState, doc.PostingHintState, doc.PostingHintsJson, doc.Status }, JsonOptions);
            var after = JsonSerializer.Serialize(new { Revision = next, Kind = input.Kind, Period = period, DocumentDate = date,
                Supplier = supplier, Currency = "SEK", GrossAmount = gross, VatAmount = vat, AnalysisState = "sorted",
                PostingHintState = "done", PostingHintsJson = hint, Status = "reviewed", PostingJson = posting }, JsonOptions);
            // Only the admin-written phrase is embedded, never text from the original.
            var (space, vector) = knowledge is null ? (null, null) : await ExpenseMemory.Embed(knowledge.Phrase, http.RequestServices, ct);

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var changed = await db.AccountingDocuments.Where(d => d.Id == id && d.Revision == input.Revision &&
                    d.ExcludedAt == null && d.Status == "needs_review" && d.PostingJson == null && d.ReviewedAt == null &&
                    d.IncomeStatementJson == null &&
                    d.AnalysisState != "queued" && d.AnalysisState != "processing" &&
                    d.PostingHintState != "queued" && d.PostingHintState != "processing")
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.Kind, input.Kind!)
                    .SetProperty(d => d.Period, (DateOnly?)period).SetProperty(d => d.DocumentDate, (DateOnly?)date)
                    .SetProperty(d => d.Supplier, supplier).SetProperty(d => d.Currency, "SEK")
                    .SetProperty(d => d.GrossAmount, (decimal?)gross).SetProperty(d => d.VatAmount, (decimal?)vat)
                    .SetProperty(d => d.AnalysisState, "sorted").SetProperty(d => d.AnalysisClaim, (Guid?)null)
                    .SetProperty(d => d.AnalysisStartedAt, (DateTimeOffset?)null)
                    .SetProperty(d => d.PostingHintState, "done").SetProperty(d => d.PostingHintStartedAt, (DateTimeOffset?)null)
                    .SetProperty(d => d.PostingHintsJson, hint)
                    .SetProperty(d => d.Status, "reviewed").SetProperty(d => d.ReviewedAt, (DateTimeOffset?)now)
                    .SetProperty(d => d.ReviewedByUserId, (Guid?)actor).SetProperty(d => d.ReviewedByAgencyId, (Guid?)null)
                    .SetProperty(d => d.PostingJson, posting).SetProperty(d => d.Revision, next), ct);
            if (changed != 1) return Results.Conflict(new { message = "Underlaget ändrades samtidigt. Uppdatera." });
            var note = string.IsNullOrWhiteSpace(reason) ? "Manuellt konterat av Taxora" : "Manuellt konterat: " + reason;
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "AdminDocumentCorrections" ("Id","DocumentId","ActorId","CreatedAt","PreviousRevision","NextRevision","BeforeJson","AfterJson","Reason")
                VALUES ({Guid.NewGuid()},{id},{actor},{now},{input.Revision},{next},{before},{after},{note})
                """, ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE "PlacementProposals" SET "State"='superseded'
                WHERE "DocumentId"={id} AND "State" IN ('proposed','needs_payment_answer')
                """, ct);
            PlacementKnowledge? learned = null;
            if (knowledge is not null)
            {
                var (stored, conflict) = await LearnedPlacementStore.Remember(db, knowledge, id, space, vector, ct);
                if (conflict)
                    return Results.Conflict(new { message = $"Sökfrasen används redan för \"{stored.Label}\" med en annan kontering. Välj en annan sökfras." });
                learned = stored;
            }
            var message = $"Ditt underlag från {supplier} är kontrollerat och klart. Du behöver inte göra något.";
            if (await db.OrganizationMembers.AnyAsync(m => m.OrganizationId == doc.OrganizationId && m.UserId == doc.UploadedByUserId, ct))
            {
                if (BankIntakeEndpoints.Enabled(http))
                    await ReviewCompletionNotifications.AddAsync(db, doc.OrganizationId, doc.UploadedByUserId, message, ct);
                else
                {
                    db.ReportNotices.Add(new ReportNotice { UserId = doc.UploadedByUserId, Message = message });
                    await db.SaveChangesAsync(ct);
                }
            }
            await tx.CommitAsync(ct);
            loggerFactory.CreateLogger("Taxora.Admin.ManualPosting").LogInformation(
                "Admin posted document manually: actor={ActorId}, document={DocumentId}, template={Template}, knowledge={KnowledgeId}",
                actor, id, input.Template, learned?.Id);
            return Results.Ok(new { message = learned is null
                ? "Underlaget är konterat och klart. Kunden har fått en notis."
                : $"Underlaget är konterat och klart. Kunden har fått en notis och Taxora känner nu igen \"{learned.Label}\"." });
        }).RequireRateLimiting("profile-update");
    }

    // Patch only category, account and kind so loan lines, confirmations and memory are kept.
    private static string Hint(string? json, string? category, string? account, string kind)
    {
        JsonObject? node = null;
        try { node = json is null ? null : JsonNode.Parse(json) as JsonObject; } catch (JsonException) { }
        if (node is null)
            return JsonSerializer.Serialize(new PostingHint(category ?? "complex", account, "Manuellt konterad av Taxora",
                "unknown", "support-manual-v1", kind, false), JsonOptions);
        if (category is not null)
        {
            node["category"] = category;
            node["expenseAccount"] = account;
        }
        node["documentKind"] = kind;
        return node.ToJsonString();
    }
}
