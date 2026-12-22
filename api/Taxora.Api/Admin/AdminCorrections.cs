using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Data;
using Taxora.Api.Notifications;
using Taxora.Domain.Accounting;

namespace Taxora.Api.Admin;

// The parent admin group requires a current MFA session. Writes and history are superadmin-only.
public static class AdminCorrections
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public sealed record Input(Guid Revision, bool Confirmed, string? Kind, string? Supplier,
        DateOnly? DocumentDate, string? Month, string? Currency, decimal? GrossAmount, decimal? VatAmount,
        string? Category, bool IsTestDocument, string? Reason, LearnInput? Learn = null);
    // Optional: approve the placement for this company and learn the general treatment.
    public sealed record LearnInput(string? Label, string? Phrase, string? Vat, string? PaymentEvidence, bool WholeAmount);
    public sealed class HistoryRow
    {
        public Guid Id { get; set; }
        public Guid DocumentId { get; set; }
        public Guid ActorId { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public string Organization { get; set; } = "";
        public string FileName { get; set; } = "";
        public string BeforeJson { get; set; } = "";
        public string AfterJson { get; set; } = "";
        public string Reason { get; set; } = "";
    }
    private static bool ValidAmount(decimal? x) => x is >= -9999999999.99m and <= 9999999999.99m &&
        decimal.Round(x.Value, 2) == x.Value;
    private static bool PreviousTestFlag(string? json)
    {
        if (json is null) return false;
        try
        {
            using var parsed = JsonDocument.Parse(json);
            return parsed.RootElement.ValueKind == JsonValueKind.Object &&
                parsed.RootElement.TryGetProperty("isTestDocument", out var value) && value.ValueKind == JsonValueKind.True;
        }
        catch (JsonException) { return false; }
    }

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/corrections", async (int? page, TaxoraDb db, CancellationToken ct) =>
        {
            var index = Math.Clamp(page ?? 1, 1, 100000);
            var total = await db.Database.SqlQuery<int>($"""SELECT COUNT(*)::int AS "Value" FROM "AdminDocumentCorrections" """).SingleAsync(ct);
            var rows = await db.Database.SqlQuery<HistoryRow>($"""
                SELECT a."Id", a."DocumentId", a."ActorId", a."CreatedAt", a."BeforeJson", a."AfterJson", a."Reason",
                    o."DisplayName" AS "Organization", d."FileName"
                FROM "AdminDocumentCorrections" a
                JOIN "AccountingDocuments" d ON d."Id" = a."DocumentId"
                JOIN "Organizations" o ON o."Id" = d."OrganizationId"
                ORDER BY a."CreatedAt" DESC, a."Id"
                LIMIT 50 OFFSET {(index - 1) * 50}
                """).ToListAsync(ct);
            return Results.Ok(new { items = rows, total, page = index });
        });
        group.MapPost("/exceptions/{id:guid}/correct", async (Guid id, Input input, HttpContext http,
            IAntiforgery csrf, IConfiguration config, TaxoraDb db, IAccountingObjectStore store,
            ILoggerFactory loggerFactory, CancellationToken ct) =>
        {
            if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor))
                return Results.Unauthorized();
            if (await AdminSession.ActiveRole(http, actor, config) != "superadmin") return Results.StatusCode(403);
            if (!await csrf.IsRequestValidAsync(http) || !input.Confirmed) return Results.BadRequest(new { message = "Bekräfta att uppgifterna stämmer mot originalet." });
            var supplier = input.Supplier?.Trim();
            var currency = input.Currency?.Trim().ToUpperInvariant();
            var reason = input.Reason?.Trim();
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Europe/Stockholm").DateTime);
            if (input.Kind is not ("receipt" or "invoice" or "other") || string.IsNullOrWhiteSpace(supplier) ||
                supplier.Length > 250 || supplier.Any(char.IsControl) ||
                currency is not { Length: 3 } || !currency.All(c => c is >= 'A' and <= 'Z') ||
                input.DocumentDate is not DateOnly date || date > today || date.Year < today.Year - 2 ||
                !DateOnly.TryParseExact(input.Month + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var period) || period.Year < today.Year - 2 ||
                period > new DateOnly(today.Year, today.Month, 1) ||
                !ValidAmount(input.GrossAmount) || !ValidAmount(input.VatAmount) ||
                !ExpenseCategoryPolicy.IsManualCorrectionCategory(input.Category) || reason?.Length > 500 || reason?.Any(char.IsControl) == true)
                return Results.BadRequest(new { message = "Kontrollera datum, period, dokumenttyp, leverantör, valuta, belopp, moms och kostnadstyp." });
            var gross = input.GrossAmount!.Value;
            var vat = input.VatAmount!.Value;
            if (Math.Abs(vat) > Math.Abs(gross) || (vat != 0 && Math.Sign(vat) != Math.Sign(gross)))
                return Results.BadRequest(new { message = "Momsbeloppet måste stämma med totalbeloppet." });
            var learn = input.Learn;
            PlacementKnowledge? knowledge = null;
            if (learn is not null)
            {
                if (!config.GetValue<bool>(LearnedPlacementStore.Flag))
                    return Results.BadRequest(new { message = "Inlärning är inte aktiverad." });
                if (input.Kind is not ("receipt" or "invoice") || currency != "SEK" || gross <= 0 || input.IsTestDocument ||
                    !learn.WholeAmount || learn.PaymentEvidence is not ("card" or "cash" or "bank_transfer"))
                    return Results.BadRequest(new { message = "Bara kvitton och fakturor i SEK där hela beloppet avser kostnadstypen och betalsättet syns kan läras in." });
                var treatment = learn.Vat switch { "deductible" => PlacementVat.Deductible, "not_deductible" => PlacementVat.NotDeductible, _ => (PlacementVat)0 };
                knowledge = PlacementKnowledge.Create(Guid.NewGuid(), 1, learn.Label, learn.Phrase, input.Category,
                    ExpenseCategoryPolicy.SuggestedAccount(input.Category), treatment, actor, DateTimeOffset.UtcNow);
                if (knowledge is null)
                    return Results.BadRequest(new { message = "Benämning och sökfras får bara innehålla bokstäver, utan namn, nummer eller adresser. Kostnadstypen måste ha ett konto, och försäkring, fordonsskatt och trängselskatt har ingen avdragsgill moms." });
            }
            var target = AdminEndpoints.Exceptions(db, AdminEndpoints.PlacementEnabled(config)).Where(d => d.Id == id && d.Revision == input.Revision);
            var doc = await target.SingleOrDefaultAsync(ct);
            if (doc is null) return Results.Conflict(new { message = "Ärendet har ändrats eller är inte längre öppet. Uppdatera kön." });
            // Legacy metadata correction replaces the hint. Never overwrite an owner-confirmed allocation.
            if (doc.PostingHintsJson is not null)
            {
                try
                {
                    using var previous = JsonDocument.Parse(doc.PostingHintsJson);
                    if (previous.RootElement.ValueKind != JsonValueKind.Object ||
                        (previous.RootElement.TryGetProperty("ownerCategoryCorrection", out var ownerCorrection) && ownerCorrection.ValueKind != JsonValueKind.Null) ||
                        (previous.RootElement.TryGetProperty("allocation", out var allocation) && allocation.ValueKind != JsonValueKind.Null) ||
                        (previous.RootElement.TryGetProperty("loanConfirmation", out var loan) && loan.ValueKind != JsonValueKind.Null) ||
                        (previous.RootElement.TryGetProperty("leaseConfirmation", out var lease) && lease.ValueKind != JsonValueKind.Null))
                        return Results.Conflict(new { message = "Sparad fördelning eller analys måste skyddas. Eskalera ärendet." });
                }
                catch (JsonException)
                {
                    return Results.Conflict(new { message = "Tidigare analys kunde inte verifieras. Eskalera ärendet." });
                }
            }
            if (doc.ContentType is not ("application/pdf" or "image/jpeg" or "image/png" or "image/webp"))
                return Results.StatusCode(415);
            if (!store.IsConfigured) return Results.StatusCode(503);
            var bytes = await store.ReadAsync(doc.ObjectKey, ct);
            if (bytes.LongLength != doc.ByteLength || Convert.ToHexString(SHA256.HashData(bytes)) != doc.Sha256)
                return Results.Problem("Originalets integritet kunde inte verifieras.");
            // The session may have expired during storage I/O.
            if (await AdminSession.ActiveRole(http, actor, config) != "superadmin") return Results.StatusCode(403);
            var next = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;
            var category = input.Category!;
            var test = input.IsTestDocument || PreviousTestFlag(doc.PostingHintsJson);
            if (test && knowledge is not null) return Results.BadRequest(new { message = "Testunderlag kan inte läras in." });
            var account = !test && currency == "SEK" && gross > 0 && input.Kind is ("receipt" or "invoice") ? ExpenseCategoryPolicy.SuggestedAccount(category) : null;
            // When learning, the admin attests payment method and that the whole amount is this one type.
            var hint = JsonSerializer.Serialize(new PostingHint(category, account, "Manuellt kontrollerad kostnadstyp",
                knowledge is null ? "unknown" : learn!.PaymentEvidence!, "support-manual-v1", input.Kind, test,
                knowledge is null ? null : InvoiceLineValidation.Assess([new InvoiceLineReading(knowledge.Label, gross, "expense")], gross)),
                JsonOptions);
            var before = JsonSerializer.Serialize(new { doc.Revision, doc.Kind, doc.Period, doc.DocumentDate,
                doc.Supplier, doc.Currency, doc.GrossAmount, doc.VatAmount, doc.AnalysisState, doc.PostingHintState,
                doc.PostingHintsJson, doc.AnalysisModel }, JsonOptions);
            var after = JsonSerializer.Serialize(new { Revision = next, Kind = input.Kind, Period = period, DocumentDate = date,
                Supplier = supplier, Currency = currency, GrossAmount = gross, VatAmount = vat, AnalysisState = "sorted",
                PostingHintState = "done", PostingHintsJson = hint, doc.AnalysisModel }, JsonOptions);
            var note = string.IsNullOrWhiteSpace(reason) ? "Rättat mot originalet" : reason;
            // Only the admin-written phrase is embedded, never text from the original.
            var (space, vector) = knowledge is null ? (null, null) : await ExpenseMemory.Embed(knowledge.Phrase, http.RequestServices, ct);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            // Preserve original, review status, posting and attribution. Conditional UPDATE is the concurrency gate.
            var changed = await db.AccountingDocuments.Where(d => d.Id == id && d.Revision == input.Revision &&
                    d.ExcludedAt == null && d.Status == "needs_review" && d.PostingJson == null &&
                    d.AnalysisState != "queued" && d.AnalysisState != "processing" &&
                    d.PostingHintState != "queued" && d.PostingHintState != "processing" &&
                    d.Sha256 == doc.Sha256 && d.ObjectKey == doc.ObjectKey)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.Kind, input.Kind!)
                    .SetProperty(d => d.Period, (DateOnly?)period).SetProperty(d => d.DocumentDate, (DateOnly?)date)
                    .SetProperty(d => d.Supplier, supplier).SetProperty(d => d.Currency, currency)
                    .SetProperty(d => d.GrossAmount, (decimal?)gross).SetProperty(d => d.VatAmount, (decimal?)vat)
                    .SetProperty(d => d.AnalysisState, "sorted").SetProperty(d => d.AnalysisClaim, (Guid?)null)
                    .SetProperty(d => d.AnalysisStartedAt, (DateTimeOffset?)null)
                    .SetProperty(d => d.PostingHintState, "done").SetProperty(d => d.PostingHintStartedAt, (DateTimeOffset?)null)
                    .SetProperty(d => d.PostingHintsJson, hint).SetProperty(d => d.Revision, next), ct);
            if (changed != 1) return Results.Conflict(new { message = "Ärendet ändrades samtidigt. Uppdatera kön." });
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "AdminDocumentCorrections" ("Id","DocumentId","ActorId","CreatedAt","PreviousRevision","NextRevision","BeforeJson","AfterJson","Reason")
                VALUES ({Guid.NewGuid()},{id},{actor},{now},{input.Revision},{next},{before},{after},{note})
                """, ct);
            LearnedPlacementStore.Learned? learned = null;
            if (knowledge is not null)
            {
                var updated = await db.AccountingDocuments.AsNoTracking().SingleAsync(d => d.Id == id, ct);
                learned = await LearnedPlacementStore.Learn(db, updated, knowledge, actor, now, today, ct, space, vector);
                if (learned.Outcome == LearnedPlacementStore.Outcome.PhraseConflict)
                    return Results.Conflict(new { message = $"Sökfrasen används redan för \"{learned.Knowledge!.Label}\" med en annan placering. Välj en annan sökfras." });
                if (learned.Outcome == LearnedPlacementStore.Outcome.Blocked)
                    return Results.BadRequest(new { message = "Underlaget kan inte placeras: " + string.Join(", ", learned.Reasons ?? []) });
            }
            // A learned placement sends its own "waiting for your approval" notice.
            if(learned is null && !test && input.Kind is ("receipt" or "invoice") && category!="unknown" &&
                await db.OrganizationMembers.AnyAsync(m=>m.OrganizationId==doc.OrganizationId&&m.UserId==doc.UploadedByUserId,ct))
            {
                if(BankIntakeEndpoints.Enabled(http))
                    await ReviewCompletionNotifications.AddAsync(db,doc.OrganizationId,doc.UploadedByUserId,
                        "Ditt underlag har kontrollerats och finns nu uppdaterat i Taxora.",ct);
                else
                {
                    db.ReportNotices.Add(new ReportNotice{UserId=doc.UploadedByUserId,Message="Ditt underlag har kontrollerats och finns nu uppdaterat i Taxora."});
                    await db.SaveChangesAsync(ct);
                }
            }
            await tx.CommitAsync(ct);
            loggerFactory.CreateLogger("Taxora.Admin.Corrections").LogInformation("Admin corrected document: actor={ActorId}, document={DocumentId}, learned={Learned}", actor, id, learned?.Knowledge?.Id);
            if (learned is not null)
                return Results.Ok(new { message = $"Underlaget är placerat hos kunden och Taxora har lärt sig \"{learned.Knowledge!.Label}\"." +
                    (learned.Outcome == LearnedPlacementStore.Outcome.NeedsPaymentAnswer ? " Kunden får svara på hur det betalades." : "") });
            return Results.Ok(new { message = "Underlaget är korrigerat. Ordinarie granskning och kontering återstår." });
        });
    }
}
