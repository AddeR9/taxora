using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Connections;
using Taxora.Api.Data;
using Taxora.Domain.Accounting;
using Taxora.Infrastructure.Persistence.Accounting;

namespace Taxora.Api.Accounting;

// Monthly review proposal, not a dated voucher, payout reconciliation or an SIE export.
public sealed record SalesPostingLine(string Account, decimal Debit, decimal Credit);
public sealed record SalesPostingSnapshot(Guid SourceDocumentId, Guid AgencyId, Guid ApprovedBy,
    DateTimeOffset ApprovedAt, string PaymentAccount, decimal Gross, decimal Net, decimal Vat,
    SalesPostingLine[] Lines, string RuleVersion);
public sealed record SalesPostingView(string State, Guid? Revision, Guid? SourceDocumentId,
    decimal? Gross, decimal? Net, decimal? Vat, SalesPostingSnapshot? Approved, string Message);

public static class SalesPosting
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly HashSet<string> AllowedAccounts = new() { "1580", "1680", "1510", "1930" };

    public static bool IsSupported(ReportDetails details) =>
        details.Status == "verified" && details.SourceDocumentId.HasValue &&
        details.Summary is { PaidCount: > 0, PaidGross: > 0, PaidNet: > 0, PaidVat: > 0 } s &&
        s.PaidGross == s.PaidNet + s.PaidVat &&
        s.PaidGross <= 9999999999999999m &&
        decimal.Round(s.PaidGross, 2) == s.PaidGross &&
        decimal.Round(s.PaidNet, 2) == s.PaidNet && decimal.Round(s.PaidVat, 2) == s.PaidVat;

    public static SalesPostingSnapshot? Read(MonthlyReport report) =>
        report.SalesPostingJson is null ? null : JsonSerializer.Deserialize<SalesPostingSnapshot>(report.SalesPostingJson, Json);

    public static SalesPostingView View(MonthlyReport report, ReportDetails details)
    {
        var approved = Read(report);
        var summary = details.Summary;
        var state = approved is not null
            ? IsSupported(details) && approved.SourceDocumentId == details.SourceDocumentId &&
                approved.Gross == summary!.PaidGross && approved.Net == summary.PaidNet && approved.Vat == summary.PaidVat &&
                approved.RuleVersion == "akarnet-app-v1" ? "approved" : "stale"
            : details.Status == "completed_empty" && details.SourceDocumentId.HasValue ? "empty"
            : IsSupported(details) ? "ready" : "blocked";
        var message = state switch {
            "approved" => "Försäljningen är godkänd.",
            "stale" => "Rapporten har ändrats eller kan inte verifieras. Återöppna och kontrollera konteringen.",
            "empty" => "Verifierat tom rapport – ingen försäljningskontering behövs.",
            "ready" => details.ManualUpload
                ? "Manuellt uppladdad rapport. Kontrollera företag, fullständig period, appbetalningar, motkonto och moms innan godkännande."
                : "Kontrollera appbetalningar, motkonto och moms innan godkännande.",
            _ => "Försäljningen kan inte konteras automatiskt från detta underlag. Kontrollera originalet."
        };
        return new(state, report.SalesPostingRevision, details.SourceDocumentId,
            summary?.PaidGross, summary?.PaidNet, summary?.PaidVat, approved, message);
    }

    public static SalesPostingSnapshot? Create(ReportDetails details, string? account, Guid user, Guid agency)
    {
        if (!IsSupported(details) || account is null || !AllowedAccounts.Contains(account)) return null;
        var s = details.Summary!;
        var lines = new SalesPostingLine[] { new(account, s.PaidGross, 0), new("3003", 0, s.PaidNet), new("2631", 0, s.PaidVat) };
        if (lines.Sum(l => l.Debit) != lines.Sum(l => l.Credit)) return null;
        return new(details.SourceDocumentId!.Value, agency, user, DateTimeOffset.UtcNow, account,
            s.PaidGross, s.PaidNet, s.PaidVat, lines, "akarnet-app-v1");
    }
    public static string Serialize(SalesPostingSnapshot snapshot) => JsonSerializer.Serialize(snapshot, Json);

    public static bool MonthEnded(DateOnly period, DateTimeOffset now) =>
        DocumentVerificationPolicy.SalesDate(period, DocumentVerificationWriter.Today(now)) is not null;

    // The scope must prove write access at the expected revision. Approval books the month's sales at once.
    internal static async Task<DocumentVerificationWriter.Outcome?> ApproveAsync(TaxoraDb db, IQueryable<MonthlyReport> scope,
        Guid org, MonthlyReport report, SalesPostingSnapshot snapshot, Guid actor, Guid? agency, CancellationToken ct)
    {
        // Recheck revision, newest eligible original and active sync atomically.
        var target = scope.Where(r =>
            db.SourceDocuments.Where(d => d.MonthlyReportId == r.Id && d.OrganizationId == org &&
                (d.ValidationStatus == "pending_review" || d.ValidationStatus == "verified_empty"))
                .OrderByDescending(d => d.CreatedAt).ThenByDescending(d => d.Id)
                .Select(d => (Guid?)d.Id).FirstOrDefault() == snapshot.SourceDocumentId &&
            !db.SyncRuns.Any(run => run.OrganizationId == org && run.Provider == r.Source && run.Period == r.Period &&
                (run.State == "queued" || run.State == "awaiting_login" || run.State == "fetching" || run.State == "validating")));
        var json = Serialize(snapshot);
        var now = DateTimeOffset.UtcNow;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var count = await target.ExecuteUpdateAsync(s => s.SetProperty(r => r.SalesPostingJson, json)
            .SetProperty(r => r.SalesPostingRevision, (Guid?)Guid.NewGuid()), ct);
        if (count != 1) return null;
        var month = report.Period.ToString("MMMM yyyy", CultureInfo.GetCultureInfo("sv-SE"));
        var outcome = await DocumentVerificationWriter.ApplySalesAsync(db, new(org, report.Id, report.Period,
            "Taxiintäkter via Åkarnet " + month, snapshot.Lines.Select(l => new ExpenseDraftLine(l.Account, l.Debit, l.Credit)),
            actor, agency), now, ct);
        if (outcome.Result != DocumentVerificationWriter.Result.PeriodLocked) await tx.CommitAsync(ct);
        return outcome;
    }

    internal static IResult Response(DocumentVerificationWriter.Outcome? outcome, string changed) => outcome switch
    {
        null => Results.Conflict(new { message = changed }),
        { Result: DocumentVerificationWriter.Result.PeriodLocked } => Results.Conflict(new { message = BookingText(outcome) }),
        _ => Results.Ok(new { message = BookingText(outcome) })
    };

    internal static string BookingText(DocumentVerificationWriter.Outcome o) => o.Result switch
    {
        DocumentVerificationWriter.Result.Registered or DocumentVerificationWriter.Result.Unchanged => $"Försäljningen är bokförd som verifikation {o.Number}.",
        DocumentVerificationWriter.Result.Corrected => $"Försäljningen är rättad och bokförd som verifikation {o.Number}.",
        DocumentVerificationWriter.Result.PeriodLocked => "Månaden är stängd, så försäljningen kunde inte godkännas eller bokföras. Inget har ändrats.",
        _ => "Försäljningen är godkänd men kunde inte bokföras."
    };

    private sealed class BookingRow
    {
        public long RegistrationNumber { get; set; }
    }

    internal static async Task<long?> BookedNumber(TaxoraDb db, Guid org, Guid reportId, CancellationToken ct) =>
        (await db.Database.SqlQuery<BookingRow>($"""
            SELECT v."RegistrationNumber" FROM "DocumentVerifications" v
            WHERE v."OrganizationId"={org} AND v."ReportId"={reportId} AND v."Kind" IN (0,2)
              AND NOT EXISTS (SELECT 1 FROM "DocumentVerifications" r WHERE r."OriginalId"=v."Id" AND r."Kind"=1)
            """).ToListAsync(ct)).SingleOrDefault()?.RegistrationNumber;
}
