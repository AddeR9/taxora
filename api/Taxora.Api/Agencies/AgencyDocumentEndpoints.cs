using System.Security.Claims;
using System.Globalization;
using System.Text.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Connections;
using Taxora.Api.Data;

namespace Taxora.Api.Agencies;

public sealed record ReviewAccountingDocument(Guid Revision, bool Confirmed, string? Kind, string? Supplier,
    DateOnly? DocumentDate, string? Month, string? Currency, decimal? GrossAmount, decimal? VatAmount);

public sealed record PostingInput(Guid Revision, string? ExpenseAccount, string? PaymentAccount, decimal? DeductibleVat, bool Confirmed);
public sealed record SalesPostingInput(Guid? Revision, Guid SourceDocumentId, string? PaymentAccount, bool Confirmed, bool ManualSourceConfirmed = false);
public sealed record SalesReopenInput(Guid? Revision, string? Reason);
public sealed record ReopenInput(Guid Revision, string? Reason);
public sealed record PostingLine(string Account, decimal Debit, decimal Credit);
public sealed record ApprovedPosting(string ExpenseAccount, string PaymentAccount, decimal DeductibleVat,
    PostingLine[] Lines, Guid ApprovedBy, Guid AgencyId, DateTimeOffset ApprovedAt);

public static class AgencyDocumentEndpoints
{
    // The active link and membership are checked inside every document query, including the conditional review write.
    private static IQueryable<AccountingDocument> Visible(TaxoraDb db, Guid uid, Guid org, bool write = false) =>
        db.AccountingDocuments.Where(d => d.OrganizationId == org && d.ExcludedAt == null &&
            db.AgencyClientLinks.Any(l => l.OrganizationId == d.OrganizationId && l.Status == "active" &&
                db.AgencyMembers.Any(m => m.AgencyId == l.AgencyId && m.UserId == uid &&
                    (!write || m.Role == "owner" || m.Role == "admin"))));

    private static Guid? UserId(HttpContext http) =>
        Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    private static bool ValidAmount(decimal? value) =>
        value is decimal v && v >= -9999999999999999m && v <= 9999999999999999m && decimal.Round(v, 2) == v;

    // Initial bounded scope: ordinary positive SEK expense; no loan, asset, split or reverse-charge posting.
    private static readonly HashSet<string> ExpenseAccounts = new() { "5611", "5612", "5613", "5615", "5616", "5619", "6212", "6530" };
    private static readonly HashSet<string> PaymentAccounts = new() { "1930", "2440" };

    private static Task<Guid?> WriterAgency(TaxoraDb db, Guid uid, Guid org, CancellationToken ct) =>
        db.AgencyClientLinks.Where(l => l.OrganizationId == org && l.Status == "active" &&
            db.AgencyMembers.Any(m => m.AgencyId == l.AgencyId && m.UserId == uid && (m.Role == "owner" || m.Role == "admin")))
            .Select(l => l.AgencyId).FirstOrDefaultAsync(ct);

    private static IQueryable<AccountingDocument> WriterScope(TaxoraDb db, Guid uid, Guid org, Guid agency) =>
        Visible(db, uid, org, true).Where(d => db.AgencyClientLinks.Any(l =>
            l.OrganizationId == org && l.Status == "active" && l.AgencyId == agency &&
            db.AgencyMembers.Any(m => m.AgencyId == agency && m.UserId == uid && (m.Role == "owner" || m.Role == "admin"))));

    public static void MapAgencyDocumentEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/agencies/organizations/{org:guid}/documents").RequireAuthorization();
        // Same report service as the customer portal, with active agency authorization instead.
        static IQueryable<MonthlyReport> AgencyReports(TaxoraDb db, Guid uid, Guid org) =>
            db.MonthlyReports.AsNoTracking().Where(r => r.OrganizationId == org &&
                db.AgencyClientLinks.Any(l => l.OrganizationId == org && l.Status == "active" &&
                    db.AgencyMembers.Any(m => m.AgencyId == l.AgencyId && m.UserId == uid)));

        api.MapGet("/reports/{reportId:guid}/details", async (Guid org, Guid reportId, HttpContext http,
            TaxoraDb db, IWebHostEnvironment env, LegacyCloudReportReader legacyReader, IAccountingObjectStore store, CancellationToken ct) =>
        {
            var uid = UserId(http);
            if (uid is null) return Results.Unauthorized();
            var scope = AgencyReports(db, uid.Value, org).Where(r => r.Id == reportId);
            var report = await scope.FirstOrDefaultAsync(ct);
            if (report is null) return Results.NotFound();
            var details = await ReportReadService.DetailsAsync(db, report, env, legacyReader, store, ct);
            if (!await scope.AnyAsync(ct)) return Results.NotFound();
            http.Response.Headers.CacheControl = "no-store, private";
            return Results.Ok(new { details.Status, details.Summary, details.HasFile, details.ManualUpload,
                salesPosting = report.Source == "akarnet" ? SalesPosting.View(report, details) : null });
        });

        api.MapPost("/reports/{reportId:guid}/sales-posting", async (Guid org, Guid reportId, SalesPostingInput input,
            HttpContext http, IAntiforgery csrf, TaxoraDb db, IWebHostEnvironment env, LegacyCloudReportReader legacyReader, IAccountingObjectStore store, CancellationToken ct) =>
        {
            var uid = UserId(http);
            if (uid is null) return Results.Unauthorized();
            if (!await csrf.IsRequestValidAsync(http) || !input.Confirmed) return Results.BadRequest();
            var agency = await WriterAgency(db, uid.Value, org, ct);
            if (agency is null) return Results.Forbid();
            var scope = AgencyReports(db, uid.Value, org).Where(r => r.Id == reportId && r.Source == "akarnet" &&
                r.SalesPostingRevision == input.Revision && r.SalesPostingJson == null &&
                db.AgencyClientLinks.Any(l => l.OrganizationId == org && l.AgencyId == agency.Value && l.Status == "active" &&
                    db.AgencyMembers.Any(m => m.AgencyId == l.AgencyId && m.UserId == uid.Value && (m.Role == "owner" || m.Role == "admin"))));
            var report = await scope.FirstOrDefaultAsync(ct);
            if (report is null) return Results.Conflict(new { message = "Rapporten har ändrats. Uppdatera perioden." });
            var details = await ReportReadService.DetailsAsync(db, report, env, legacyReader, store, ct);
            if (details.ManualUpload && !input.ManualSourceConfirmed)
                return Results.BadRequest(new { message = "Bekräfta rapportens företagstillhörighet och fullständighet innan kontering." });
            var snapshot = SalesPosting.Create(details, input.PaymentAccount, uid.Value, agency.Value);
            if (snapshot is null || snapshot.SourceDocumentId != input.SourceDocumentId)
                return Results.Conflict(new { message = "Rapporten eller beloppen kan inte verifieras. Uppdatera perioden." });
            // Recheck authorization, revision, newest eligible original and active sync atomically.
            var target = scope.Where(r =>
                db.SourceDocuments.Where(d => d.MonthlyReportId == r.Id && d.OrganizationId == org &&
                    (d.ValidationStatus == "pending_review" || d.ValidationStatus == "verified_empty"))
                    .OrderByDescending(d => d.CreatedAt).ThenByDescending(d => d.Id)
                    .Select(d => (Guid?)d.Id).FirstOrDefault() == snapshot.SourceDocumentId &&
                !db.SyncRuns.Any(run => run.OrganizationId == org && run.Provider == r.Source && run.Period == r.Period &&
                    (run.State == "queued" || run.State == "awaiting_login" || run.State == "fetching" || run.State == "validating")));
            var json = SalesPosting.Serialize(snapshot);
            var count = await target.ExecuteUpdateAsync(s => s.SetProperty(r => r.SalesPostingJson, json)
                .SetProperty(r => r.SalesPostingRevision, (Guid?)Guid.NewGuid()), ct);
            return count == 1 ? Results.Ok(new { message = "Försäljningskonteringen har godkänts. Ingen bokföring har skett." })
                : Results.Conflict(new { message = "Rapporten har ändrats eller hämtas om. Uppdatera perioden." });
        });

        api.MapPost("/reports/{reportId:guid}/sales-reopen", async (Guid org, Guid reportId, SalesReopenInput input,
            HttpContext http, IAntiforgery csrf, TaxoraDb db, CancellationToken ct) =>
        {
            var uid = UserId(http);
            if (uid is null) return Results.Unauthorized();
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest();
            var agency = await WriterAgency(db, uid.Value, org, ct);
            if (agency is null) return Results.Forbid();
            var reason = input.Reason?.Trim();
            if (string.IsNullOrWhiteSpace(reason) || reason.Length > 500 || reason.Any(char.IsControl)) return Results.BadRequest();
            var scope = AgencyReports(db, uid.Value, org).Where(r => r.Id == reportId && r.Source == "akarnet" &&
                r.SalesPostingRevision == input.Revision && r.SalesPostingJson != null &&
                db.AgencyClientLinks.Any(l => l.OrganizationId == org && l.AgencyId == agency.Value && l.Status == "active" &&
                    db.AgencyMembers.Any(m => m.AgencyId == l.AgencyId && m.UserId == uid.Value && (m.Role == "owner" || m.Role == "admin"))));
            var report = await scope.FirstOrDefaultAsync(ct);
            if (report is null) return Results.Conflict(new { message = "Konteringen har ändrats. Uppdatera perioden." });
            var history = report.SalesPostingHistoryJson is null ? new List<JsonElement>() :
                JsonSerializer.Deserialize<List<JsonElement>>(report.SalesPostingHistoryJson) ?? new();
            history.Add(JsonSerializer.SerializeToElement(new { posting = SalesPosting.Read(report), report.SalesPostingRevision,
                reopenedAt = DateTimeOffset.UtcNow, reopenedBy = uid.Value, agencyId = agency.Value, reason }));
            var audit = JsonSerializer.Serialize(history);
            var count = await scope.ExecuteUpdateAsync(s => s.SetProperty(r => r.SalesPostingHistoryJson, audit)
                .SetProperty(r => r.SalesPostingJson, (string?)null).SetProperty(r => r.SalesPostingRevision, (Guid?)Guid.NewGuid()), ct);
            return count == 1 ? Results.Ok(new { message = "Försäljningskonteringen har återöppnats." })
                : Results.Conflict(new { message = "Konteringen har ändrats. Uppdatera perioden." });
        });

        api.MapGet("/reports/{reportId:guid}/file", async (Guid org, Guid reportId, HttpContext http,
            TaxoraDb db, IWebHostEnvironment env, LegacyCloudReportReader legacyReader, IAccountingObjectStore store, CancellationToken ct) =>
        {
            var uid = UserId(http);
            if (uid is null) return Results.Unauthorized();
            var scope = AgencyReports(db, uid.Value, org).Where(r => r.Id == reportId);
            var report = await scope.FirstOrDefaultAsync(ct);
            if (report is null) return Results.NotFound();
            return await ReportReadService.DownloadAsync(db, report, http, env, legacyReader, store, () => scope.AnyAsync(ct), ct);
        });
        api.MapGet("/periods", async (Guid org, Guid? customerId, HttpContext http, TaxoraDb db, IConfiguration config, CancellationToken ct) =>
        {
            var uid = UserId(http);
            if (uid is null) return Results.Unauthorized();
            var links = db.AgencyClientLinks.Where(l => l.OrganizationId == org && l.Status == "active" &&
                db.AgencyMembers.Any(m => m.AgencyId == l.AgencyId && m.UserId == uid));
            if (!await links.AnyAsync(ct)) return Results.Forbid();
            // Aggregate across the entire organization, not the currently displayed document page.
            var counts = await Visible(db, uid.Value, org).AsNoTracking()
                .GroupBy(d => d.Period)
                .Select(g => new { Period = g.Key, Total = g.Count(), Reviewed = g.Count(d => d.Status == "reviewed"),
                    Posted = g.Count(d => d.Status == "reviewed" && d.PostingJson != null),
                    Analyzing = g.Count(d => d.AnalysisState == "queued" || d.AnalysisState == "processing") })
                .ToListAsync(ct);
            var reports = await db.MonthlyReports.AsNoTracking()
                .Where(r => r.OrganizationId == org && links.Any())
                .OrderByDescending(r => r.Period).ThenBy(r => r.Source).ThenBy(r => r.Id)
                .Select(r => new { r.Id, r.Period, r.Source, r.Status }).ToListAsync(ct);
            if (!await links.AnyAsync(ct)) return Results.Forbid();
            http.Response.Headers.CacheControl = "no-store";
            var scopedLinks = links.Where(l => l.CustomerUserId == customerId && customerId != null);
            var pushAvailable = config.GetValue<bool>("Push:Enabled") && await db.DevicePushSubscriptions.AnyAsync(s =>
                s.UserId == customerId && scopedLinks.Any(), ct);
            var cooldown = config.GetValue<bool>("Push:StagingTestCooldown") &&
                !string.IsNullOrWhiteSpace(config["Staging:PreviewPassword"]) ? TimeSpan.FromSeconds(10) : TimeSpan.FromHours(24);
            var cutoff = DateTimeOffset.UtcNow - cooldown;
            var reminderRows = await db.AgencyReminders.AsNoTracking()
                .Where(r => r.OrganizationId == org && r.CustomerUserId == customerId && r.Period != null &&
                    r.AcceptedAt != null && r.CreatedAt > cutoff && scopedLinks.Any(l => l.AgencyId == r.AgencyId))
                .Select(r => new { r.Period, r.CreatedAt }).ToListAsync(ct);
            var reminders = reminderRows.Select(r => new { month = r.Period!.Value.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture),
                retryAt = r.CreatedAt + cooldown });
            return Results.Ok(new { counts, reports, pushAvailable, reminders });
        });
        api.MapGet("", async (Guid org, int? page, string? month, string? status, Guid? documentId, HttpContext http, TaxoraDb db, CancellationToken ct) =>
        {
            var uid = UserId(http);
            if (uid is null) return Results.Unauthorized();
            if (page is < 0 or > 10000) return Results.BadRequest();
            if (!await db.AgencyClientLinks.AnyAsync(l => l.OrganizationId == org && l.Status == "active" &&
                db.AgencyMembers.Any(m => m.AgencyId == l.AgencyId && m.UserId == uid), ct)) return Results.StatusCode(StatusCodes.Status403Forbidden);
            http.Response.Headers.CacheControl = "no-store";
            var query = Visible(db, uid.Value, org).AsNoTracking();
            if (documentId.HasValue) query = query.Where(d => d.Id == documentId.Value);
            if (month == "unassigned") query = query.Where(d => d.Period == null);
            else if (!string.IsNullOrEmpty(month))
            {
                if (!DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var requested))
                    return Results.BadRequest();
                query = query.Where(d => d.Period == requested);
            }
            if (status == "pending") query = query.Where(d => d.Status == "needs_review");
            else if (status == "reviewed") query = query.Where(d => d.Status == "reviewed");
            else if (!string.IsNullOrEmpty(status)) return Results.BadRequest();
            var documents = await query
                .OrderByDescending(d => d.Period).ThenByDescending(d => d.CreatedAt).ThenBy(d => d.Id)
                .Skip((page ?? 0) * 100).Take(100).ToListAsync(ct);
            return Results.Ok(documents.Select(d => new { d.Id, d.FileName, d.Kind, d.Period, d.DocumentDate, d.Supplier,
                d.GrossAmount, d.VatAmount, d.Currency, d.Status, d.AnalysisState, d.Revision, d.ReviewedAt,
                d.PostingJson, d.PostingHintsJson, d.PostingHintState, d.PostingHintStartedAt, d.IncomeStatementJson,
                portalAssessment = DocumentReadModel.Describe(d) }));
        });

        api.MapGet("/{id:guid}/original", async (Guid org, Guid id, HttpContext http, TaxoraDb db,
            IAccountingObjectStore store, CancellationToken ct) =>
        {
            var uid = UserId(http);
            if (uid is null) return Results.Unauthorized();
            var doc = await Visible(db, uid.Value, org).AsNoTracking().FirstOrDefaultAsync(d => d.Id == id, ct);
            if (doc is null) return Results.NotFound();
            if (!store.IsConfigured) return Results.StatusCode(503);
            var bytes = await store.ReadAsync(doc.ObjectKey, ct);
            if (bytes.LongLength != doc.ByteLength || Convert.ToHexString(SHA256.HashData(bytes)) != doc.Sha256)
                return Results.Problem("Originalets integritet kunde inte verifieras.");
            if (!await Visible(db, uid.Value, org).AnyAsync(d => d.Id == id, ct)) return Results.NotFound();
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.File(bytes, "application/octet-stream", doc.FileName);
        });

        api.MapPost("/{id:guid}/posting-hint", async (Guid org, Guid id, ReopenInput input, HttpContext http,
            IAntiforgery csrf, TaxoraDb db, IAccountingAnalyzer analyzer, CancellationToken ct) =>
        {
            var uid = UserId(http);
            if (uid is null) return Results.Unauthorized();
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest();
            if (!analyzer.Enabled) return Results.StatusCode(503);
            var agency = await WriterAgency(db, uid.Value, org, ct);
            if (agency is null) return Results.Forbid();
            var count = await WriterScope(db, uid.Value, org, agency.Value)
                .Where(d => d.Id == id && d.Revision == input.Revision &&
                    ((d.PostingHintState == null && d.PostingHintsJson == null) ||
                     (d.PostingHintState == "done" && d.PostingHintStartedAt == null && d.PostingHintsJson != null &&
                      d.PostingHintsJson.Contains("\"ruleVersion\":\"bas-example-v1\"") &&
                      d.PostingHintsJson.Contains("\"expenseAccount\":null"))) &&
                    d.PostingJson == null && d.ByteLength <= 10 * 1024 * 1024 &&
                    d.AnalysisState != "queued" && d.AnalysisState != "processing" && d.AnalysisState != "manual_akarnet" && d.IncomeStatementJson == null && d.AnalysisState != "income_review")
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.PostingHintState, "queued")
                    .SetProperty(d => d.Revision, Guid.NewGuid()), ct);
            return count == 1 ? Results.Ok(new { message = "Underlaget har köats för kostnadstolkning." })
                : Results.Conflict(new { message = "Underlaget kan inte analyseras på nytt." });
        });

        api.MapPost("/{id:guid}/posting", async (Guid org, Guid id, PostingInput input, HttpContext http,
            IAntiforgery csrf, TaxoraDb db, CancellationToken ct) =>
        {
            var uid = UserId(http);
            if (uid is null) return Results.Unauthorized();
            if (!await csrf.IsRequestValidAsync(http) || !input.Confirmed) return Results.BadRequest();
            var agency = await WriterAgency(db, uid.Value, org, ct);
            if (agency is null) return Results.Forbid();
            if (input.ExpenseAccount is null || !ExpenseAccounts.Contains(input.ExpenseAccount) ||
                input.PaymentAccount is null || !PaymentAccounts.Contains(input.PaymentAccount) ||
                !ValidAmount(input.DeductibleVat) || input.DeductibleVat < 0)
                return Results.BadRequest(new { message = "Välj konton och ange avdragsgill moms." });
            var target = WriterScope(db, uid.Value, org, agency.Value).Where(d => d.Id == id &&
                d.Revision == input.Revision && d.Status == "reviewed" && d.AnalysisState != "manual_akarnet" && d.IncomeStatementJson == null && d.AnalysisState != "income_review" && d.PostingJson == null &&
                d.PostingHintState != "queued" && d.PostingHintState != "processing" && d.Period != null && d.Currency == "SEK" && (d.Kind == "receipt" || d.Kind == "invoice"));
            var doc = await target.AsNoTracking().FirstOrDefaultAsync(ct);
            if (doc is null) return Results.Conflict(new { message = "Underlaget har ändrats eller stöds inte av den enkla konteringen." });
            if (doc.GrossAmount is not decimal gross || gross <= 0 || doc.VatAmount is not decimal vat ||
                vat < 0 || vat > gross || input.DeductibleVat!.Value > vat || input.DeductibleVat.Value >= gross)
                return Results.BadRequest(new { message = "Kontrollera belopp och avdragsgill moms. Avancerad kontering stöds ännu inte." });
            if(doc.PostingHintsJson!=null)
            {
                PostingHint? hint;
                try{hint=JsonSerializer.Deserialize<PostingHint>(doc.PostingHintsJson,new JsonSerializerOptions(JsonSerializerDefaults.Web));}
                catch(JsonException){return Results.Conflict(new {message="Klassificeringen behöver granskas."});}
                if(hint is not null && (LeaseRules.IsLease(hint.Category,hint.InvoiceLines)||hint.ExpenseAccount=="5615") &&
                    (LeaseRules.Breakdown(hint.InvoiceLines,gross) is null||hint.LeaseConfirmation is null||input.ExpenseAccount!="5615"))
                    return Results.Conflict(new {message="Leasingunderlaget kräver särskild bedömning innan kontering."});
            }
            var deductible = input.DeductibleVat.Value;
            var lines = new List<PostingLine> { new(input.ExpenseAccount, gross - deductible, 0) };
            if (deductible > 0) lines.Add(new("2641", deductible, 0));
            lines.Add(new(input.PaymentAccount, 0, gross));
            if (lines.Sum(l => l.Debit) != lines.Sum(l => l.Credit)) return Results.BadRequest();
            var posting = JsonSerializer.Serialize(new ApprovedPosting(input.ExpenseAccount, input.PaymentAccount,
                deductible, lines.ToArray(), uid.Value, agency.Value, DateTimeOffset.UtcNow), new JsonSerializerOptions(JsonSerializerDefaults.Web));
            var count = await target.ExecuteUpdateAsync(s => s.SetProperty(d => d.PostingJson, posting)
                .SetProperty(d => d.Revision, Guid.NewGuid()), ct);
            return count == 1 ? Results.Ok(new { message = "Konteringsförslaget har godkänts. Det är inte bokfört." })
                : Results.Conflict(new { message = "Underlaget har ändrats. Uppdatera listan." });
        });

        api.MapPost("/{id:guid}/reopen", async (Guid org, Guid id, ReopenInput input, HttpContext http,
            IAntiforgery csrf, TaxoraDb db, CancellationToken ct) =>
        {
            var uid = UserId(http);
            if (uid is null) return Results.Unauthorized();
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest();
            var agency = await WriterAgency(db, uid.Value, org, ct);
            if (agency is null) return Results.Forbid();
            var reason = input.Reason?.Trim();
            if (string.IsNullOrWhiteSpace(reason) || reason.Length > 500 || reason.Any(char.IsControl))
                return Results.BadRequest(new { message = "Ange varför underlaget behöver återöppnas." });
            var target = WriterScope(db, uid.Value, org, agency.Value).Where(d => d.Id == id &&
                d.Revision == input.Revision && d.Status == "reviewed");
            var doc = await target.AsNoTracking().FirstOrDefaultAsync(ct);
            if (doc is null) return Results.Conflict(new { message = "Underlaget har ändrats. Uppdatera listan." });
            var history = doc.ReviewHistoryJson is null ? new List<JsonElement>() :
                JsonSerializer.Deserialize<List<JsonElement>>(doc.ReviewHistoryJson) ?? new();
            history.Add(JsonSerializer.SerializeToElement(new {
                doc.Revision, doc.Kind, doc.Period, doc.Supplier, doc.DocumentDate, doc.Currency, doc.GrossAmount,
                doc.VatAmount, doc.ReviewBeforeJson, doc.ReviewedAt, doc.ReviewedByUserId, doc.ReviewedByAgencyId,
                doc.PostingJson, reopenedAt = DateTimeOffset.UtcNow, reopenedBy = uid.Value, agencyId = agency.Value, reason
            }));
            var audit = JsonSerializer.Serialize(history);
            var count = await target.ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, "needs_review")
                .SetProperty(d => d.ReviewHistoryJson, audit).SetProperty(d => d.PostingJson, (string?)null)
                .SetProperty(d => d.ReviewedAt, (DateTimeOffset?)null).SetProperty(d => d.ReviewedByUserId, (Guid?)null)
                .SetProperty(d => d.ReviewedByAgencyId, (Guid?)null).SetProperty(d => d.Revision, Guid.NewGuid()), ct);
            return count == 1 ? Results.Ok(new { message = "Underlaget är återöppnat. Granskning och kontering behöver godkännas på nytt." })
                : Results.Conflict(new { message = "Underlaget har ändrats. Uppdatera listan." });
        });

        // No export endpoint until sales, account plan, period and duplicate controls are implemented.
        // This gate is server-owned and intentionally fail-closed, even when all simple drafts are approved.
        api.MapGet("/export-readiness", async (Guid org, string month, HttpContext http, TaxoraDb db, CancellationToken ct) =>
        {
            var uid = UserId(http);
            if (uid is null) return Results.Unauthorized();
            if (!DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var period))
                return Results.BadRequest();
            if (await WriterAgency(db, uid.Value, org, ct) is null) return Results.Forbid();
            var documents = Visible(db, uid.Value, org).AsNoTracking();
            var unassigned = await documents.CountAsync(d => d.Period == null, ct);
            var count = await documents.CountAsync(d => d.Period == period, ct);
            var reviewed = await documents.CountAsync(d => d.Period == period && d.Status == "reviewed", ct);
            var posted = await documents.CountAsync(d => d.Period == period && d.Status == "reviewed" && d.PostingJson != null, ct);
            http.Response.Headers.CacheControl = "no-store, private";
            return Results.Ok(new { canExport = false, count, reviewed, posted, unassigned,
                message = "SIE-export är ännu inte aktiverad. Avstämning, verifikationsdatum, kontoplan och exportkontroller återstår." });
        });

        api.MapPost("/{id:guid}/review", async (Guid org, Guid id, ReviewAccountingDocument input,
            HttpContext http, IAntiforgery csrf, TaxoraDb db, CancellationToken ct) =>
        {
            var uid = UserId(http);
            if (uid is null) return Results.Unauthorized();
            if (!await csrf.IsRequestValidAsync(http) || !input.Confirmed) return Results.BadRequest();
            var agency = await db.AgencyClientLinks.Where(l => l.OrganizationId == org && l.Status == "active" &&
                db.AgencyMembers.Any(m => m.AgencyId == l.AgencyId && m.UserId == uid && (m.Role == "owner" || m.Role == "admin")))
                .Select(l => l.AgencyId).FirstOrDefaultAsync(ct);
            if (agency is null) return Results.Forbid();
            var supplier = input.Supplier?.Trim();
            var currency = input.Currency?.Trim().ToUpperInvariant();
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Europe/Stockholm").DateTime);
            if (input.Kind is not ("receipt" or "invoice" or "other") ||
                string.IsNullOrWhiteSpace(supplier) || supplier.Length > 250 || supplier.Any(char.IsControl) ||
                currency is not { Length: 3 } || !currency.All(c => c is >= 'A' and <= 'Z') ||
                input.DocumentDate is not DateOnly date || date > today || date.Year < today.Year - 2 ||
                !DateOnly.TryParseExact(input.Month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var period) ||
                period.Year < today.Year - 2 || period > new DateOnly(today.Year, today.Month, 1) ||
                !ValidAmount(input.GrossAmount) || !ValidAmount(input.VatAmount))
                return Results.BadRequest(new { message = "Kontrollera datum, månad, dokumenttyp, leverantör, valuta och belopp. Ange endast moms som framgår av originalet." });
            var gross = input.GrossAmount!.Value;
            var vat = input.VatAmount!.Value;
            if (Math.Abs(vat) > Math.Abs(gross) || (vat != 0 && Math.Sign(vat) != Math.Sign(gross)))
                return Results.BadRequest(new { message = "Momsbeloppet måste stämma med totalbeloppets tecken och storlek." });
            var target = Visible(db, uid.Value, org, true).Where(d => d.Id == id &&
                d.Revision == input.Revision && d.Status == "needs_review" &&
                d.AnalysisState != "queued" && d.AnalysisState != "processing" && d.AnalysisState != "manual_akarnet" && d.IncomeStatementJson == null && d.AnalysisState != "income_review" &&
                db.AgencyClientLinks.Any(l => l.OrganizationId == org && l.Status == "active" && l.AgencyId == agency &&
                    db.AgencyMembers.Any(m => m.AgencyId == agency && m.UserId == uid && (m.Role == "owner" || m.Role == "admin"))));
            var before = await target.AsNoTracking().Select(d => new { d.Kind, d.Period, d.DocumentDate, d.Supplier,
                d.Currency, d.GrossAmount, d.VatAmount, d.AnalysisState, d.AnalysisModel, d.Revision }).FirstOrDefaultAsync(ct);
            if (before is null) return Results.Conflict(new { message = "Underlaget har ändrats eller kan inte granskas. Uppdatera listan." });
            // Revision + active access are rechecked by the same atomic update that writes the audit snapshot.
            var audit = JsonSerializer.Serialize(before);
            var now = DateTimeOffset.UtcNow;
            var next = Guid.NewGuid();
            var count = await target.ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, "reviewed")
                .SetProperty(d => d.Kind, input.Kind!).SetProperty(d => d.Period, (DateOnly?)period)
                .SetProperty(d => d.DocumentDate, (DateOnly?)date).SetProperty(d => d.Supplier, supplier)
                .SetProperty(d => d.Currency, currency).SetProperty(d => d.GrossAmount, (decimal?)gross)
                .SetProperty(d => d.VatAmount, (decimal?)vat)
                .SetProperty(d => d.ReviewBeforeJson, audit)
                .SetProperty(d => d.ReviewedAt, (DateTimeOffset?)now)
                .SetProperty(d => d.ReviewedByUserId, uid).SetProperty(d => d.ReviewedByAgencyId, agency)
                .SetProperty(d => d.Revision, next), ct);
            return count == 1 ? Results.Ok(new { message = "Underlaget har granskats. Det är inte bokfört." })
                : Results.Conflict(new { message = "Underlaget har ändrats, saknar uppgifter eller kan inte granskas. Uppdatera listan." });
        });
    }
}
