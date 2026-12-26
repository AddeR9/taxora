using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;
using Taxora.Api.Notifications;
using Taxora.Domain.Accounting;
using Taxora.Infrastructure.Persistence.Accounting;

namespace Taxora.Api.Accounting;

// Shared by Taxora admin and agencies: validate, complete the document and tell the customer.
internal static class ManualPostingWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public sealed record Input(Guid Revision, bool Confirmed, string? Kind, string? Supplier, DateOnly? DocumentDate,
        string? Month, decimal? GrossAmount, decimal? VatAmount, string? Template, string? Category, bool DeductVat,
        string? PaymentAccount, string? LoanAccount, decimal? Principal, decimal? Interest, decimal? Fees,
        string? Reason, LearnInput? Learn = null, DateOnly? PaymentDate = null);
    public sealed record LearnInput(string? Label, string? Phrase);
    internal sealed record Valid(string Kind, string Supplier, DateOnly Date, DateOnly Period, decimal Gross, decimal Vat,
        ManualPostingTemplate Template, ManualPostingResult Built, string? Category, string? Reason, DateOnly? PaymentDate);

    internal static bool CanPost(AccountingDocument d, PostingHint? h, bool allowReviewed = false) =>
        d.ExcludedAt == null && d.PostingJson == null && d.IncomeStatementJson == null &&
        (d.Status == "needs_review" && d.ReviewedAt == null || allowReviewed && d.Status == "reviewed") &&
        (d.Currency is null or "SEK") &&
        d.AnalysisState is not ("manual_akarnet" or "income_review" or "queued" or "processing") &&
        d.PostingHintState is not ("queued" or "processing") &&
        h?.Allocation is null && h?.LeaseConfirmation is null && h?.IsTestDocument != true;

    // The account always follows the category; leasing needs its own review.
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

    internal static (Valid? Valid, string? Error) Validate(Input input)
    {
        var supplier = input.Supplier?.Trim();
        var reason = input.Reason?.Trim();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Europe/Stockholm").DateTime);
        if (!input.Confirmed) return (null, "Bekräfta att konteringen stämmer mot originalet.");
        if (input.Kind is not ("receipt" or "invoice") || string.IsNullOrWhiteSpace(supplier) ||
            supplier.Length > 250 || supplier.Any(char.IsControl) ||
            input.DocumentDate is not DateOnly date || date > today || date.Year < today.Year - 2 ||
            !DateOnly.TryParseExact(input.Month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var period) ||
            period.Year < today.Year - 2 || period > new DateOnly(today.Year, today.Month, 1) ||
            input.GrossAmount is not decimal gross || input.VatAmount is not decimal vat ||
            input.PaymentDate is DateOnly paid && (paid > today || paid.Year < today.Year - 2) ||
            reason?.Length > 500 || reason?.Any(char.IsControl) == true)
            return (null, "Kontrollera dokumenttyp, leverantör, datum, betaldatum, period, belopp och moms.");
        var template = input.Template switch { "expense" => ManualPostingTemplate.Expense, "loan" => ManualPostingTemplate.Loan, _ => (ManualPostingTemplate)0 };
        var built = ManualPosting.Build(new(template, gross, vat, input.PaymentAccount, input.Category, input.DeductVat,
            input.LoanAccount, input.Principal ?? 0m, input.Interest ?? 0m, input.Fees ?? 0m));
        if (built.Error is not null) return (null, Errors.GetValueOrDefault(built.Error, "Konteringen kunde inte skapas."));
        return (new(input.Kind, supplier, date, period, gross, vat, template,
            built, template == ManualPostingTemplate.Expense ? input.Category : null, string.IsNullOrWhiteSpace(reason) ? null : reason,
            input.PaymentAccount == "2440" ? null : input.PaymentDate), null);
    }

    // Only the treatment is learned: label and phrase are written by a person, never taken from the original.
    internal static PlacementKnowledge? Knowledge(Valid v, LearnInput learn, Guid actor) =>
        v.Template != ManualPostingTemplate.Expense ? null :
        PlacementKnowledge.Create(Guid.NewGuid(), 1, learn.Label, learn.Phrase, v.Category, v.Built.ExpenseAccount,
            v.Built.DeductibleVat > 0m ? PlacementVat.Deductible : PlacementVat.NotDeductible, actor, DateTimeOffset.UtcNow);

    internal sealed record Completed(Guid Revision, string Hint, string Posting, DocumentVerificationWriter.Outcome Verification);

    internal const string PeriodLockedText = "Perioden är stängd, så underlaget kunde inte bokföras. Inget har ändrats.";

    internal static string VerificationText(DocumentVerificationWriter.Outcome o) => o.Result switch
    {
        DocumentVerificationWriter.Result.Registered or DocumentVerificationWriter.Result.Unchanged => $" Bokfört som verifikation {o.Number}.",
        DocumentVerificationWriter.Result.Corrected => $" Tidigare verifikation är rättad och ersatt av verifikation {o.Number}.",
        DocumentVerificationWriter.Result.Reversed => " Tidigare verifikation är rättad. Bokförs igen när betalningen är känd.",
        _ => " Bokförs när betalningen är känd."
    };

    // Caller owns the transaction and passes the scope that proves write access.
    internal static async Task<Completed?> Complete(TaxoraDb db, IQueryable<AccountingDocument> scope, AccountingDocument doc,
        Valid v, Input input, Guid actor, Guid? agency, string source, Guid? knowledgeId, DateTimeOffset now, CancellationToken ct)
    {
        var next = Guid.NewGuid();
        var hint = Hint(doc.PostingHintsJson, v.Category, v.Built.ExpenseAccount, v.Kind);
        var posting = JsonSerializer.Serialize(new { source, ruleVersion = ManualPosting.Version,
            template = input.Template, category = v.Category, expenseAccount = v.Built.ExpenseAccount,
            loanAccount = v.Template == ManualPostingTemplate.Loan ? input.LoanAccount : null,
            paymentAccount = input.PaymentAccount, deductibleVat = v.Built.DeductibleVat, lines = v.Built.Lines,
            approvedBy = actor, approvedAt = now, agencyId = agency, knowledgeId, reason = v.Reason }, JsonOptions);
        var before = JsonSerializer.Serialize(new { doc.Kind, doc.Period, doc.DocumentDate, doc.Supplier, doc.Currency,
            doc.GrossAmount, doc.VatAmount, doc.AnalysisState, doc.AnalysisModel, doc.Revision }, JsonOptions);
        var changed = await scope.Where(d => d.Id == doc.Id && d.Revision == doc.Revision &&
                d.ExcludedAt == null && d.PostingJson == null && d.IncomeStatementJson == null &&
                (d.Status == "needs_review" || d.Status == "reviewed") &&
                d.AnalysisState != "queued" && d.AnalysisState != "processing" &&
                d.PostingHintState != "queued" && d.PostingHintState != "processing")
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Kind, v.Kind)
                .SetProperty(d => d.Period, (DateOnly?)v.Period).SetProperty(d => d.DocumentDate, (DateOnly?)v.Date)
                .SetProperty(d => d.Supplier, v.Supplier).SetProperty(d => d.Currency, "SEK")
                .SetProperty(d => d.GrossAmount, (decimal?)v.Gross).SetProperty(d => d.VatAmount, (decimal?)v.Vat)
                .SetProperty(d => d.AnalysisState, "sorted").SetProperty(d => d.AnalysisClaim, (Guid?)null)
                .SetProperty(d => d.AnalysisStartedAt, (DateTimeOffset?)null)
                .SetProperty(d => d.PostingHintState, "done").SetProperty(d => d.PostingHintStartedAt, (DateTimeOffset?)null)
                .SetProperty(d => d.PostingHintsJson, hint)
                .SetProperty(d => d.ReviewBeforeJson, d => d.ReviewBeforeJson ?? before)
                .SetProperty(d => d.Status, "reviewed").SetProperty(d => d.ReviewedAt, (DateTimeOffset?)now)
                .SetProperty(d => d.ReviewedByUserId, (Guid?)actor).SetProperty(d => d.ReviewedByAgencyId, agency)
                .SetProperty(d => d.PostingJson, posting).SetProperty(d => d.Revision, next), ct);
        if (changed != 1) return null;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "PlacementProposals" SET "State"='superseded'
            WHERE "DocumentId"={doc.Id} AND "State" IN ('proposed','needs_payment_answer')
            """, ct);
        var label = v.Category is { } c ? ExpenseCategoryPolicy.ManualLabels.GetValueOrDefault(c) : "Billån";
        var verification = await DocumentVerificationWriter.ApplyAsync(db, new(doc.OrganizationId, doc.Id, v.Kind, v.Date,
            v.Supplier, label, v.Built.Lines, input.PaymentAccount, v.PaymentDate, actor, agency, source), now, ct);
        return new(next, hint, posting, verification);
    }

    // Caller owns the transaction.
    internal static async Task Notify(HttpContext http, TaxoraDb db, AccountingDocument doc, string message, CancellationToken ct)
    {
        if (!await db.OrganizationMembers.AnyAsync(m => m.OrganizationId == doc.OrganizationId && m.UserId == doc.UploadedByUserId, ct))
            return;
        if (BankIntakeEndpoints.Enabled(http))
            await ReviewCompletionNotifications.AddAsync(db, doc.OrganizationId, doc.UploadedByUserId, message, ct);
        else
        {
            db.ReportNotices.Add(new ReportNotice { UserId = doc.UploadedByUserId, Message = message });
            await db.SaveChangesAsync(ct);
        }
    }

    // Patch only category, account and kind so loan lines, confirmations and memory are kept.
    private static string Hint(string? json, string? category, string? account, string kind)
    {
        JsonObject? node = null;
        try { node = json is null ? null : JsonNode.Parse(json) as JsonObject; } catch (JsonException) { }
        if (node is null)
            return JsonSerializer.Serialize(new PostingHint(category ?? "complex", account, "Manuellt konterad",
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
