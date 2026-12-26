using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;
using Taxora.Domain.Accounting;
using Taxora.Infrastructure.Persistence.Accounting;

namespace Taxora.Api.Accounting;

// Cash method without bank matching: the customer's own confirmation of payment books the approved posting.
internal static class PaymentConfirmation
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public sealed record Input(Guid Revision, DateOnly? PaymentDate, string? PaidFrom, bool Confirmed);
    internal enum Result { Booked, Invalid, NotFound, AlreadyBooked, Unsupported, PeriodLocked }

    private sealed class Booking
    {
        public Guid DocumentId { get; set; }
        public long RegistrationNumber { get; set; }
        public int FiscalYear { get; set; }
    }

    internal static async Task<Dictionary<Guid, (long Number, int Year)>> Booked(TaxoraDb db, Guid org, CancellationToken ct) =>
        (await db.Database.SqlQuery<Booking>($"""
            SELECT v."DocumentId",v."RegistrationNumber",v."FiscalYear" FROM "DocumentVerifications" v
            WHERE v."OrganizationId"={org} AND v."Kind" IN (0,2) AND v."DocumentId" IS NOT NULL
              AND NOT EXISTS (SELECT 1 FROM "DocumentVerifications" r WHERE r."OriginalId"=v."Id" AND r."Kind"=1)
            """).ToListAsync(ct)).ToDictionary(b => b.DocumentId, b => (b.RegistrationNumber, b.FiscalYear));

    // Booked, waiting for payment, or nothing to show for documents that are not completed.
    internal static object? View(AccountingDocument d, Dictionary<Guid, (long Number, int Year)> booked) =>
        d.Status != "reviewed" || d.PostingJson is null ? null
        : booked.TryGetValue(d.Id, out var b) ? new { state = "booked", number = b.Number, year = b.Year }
        : new { state = "awaiting_payment", number = (long?)null, year = (int?)null };

    internal static async Task<(Result Result, long? Number)> ConfirmAsync(TaxoraDb db, IQueryable<AccountingDocument> scope,
        Guid id, Input input, Guid actor, Guid? agency, DateTimeOffset now, CancellationToken ct)
    {
        var today = DocumentVerificationWriter.Today(now);
        var paidAccount = DocumentVerificationPolicy.PaidFromAccount(input.PaidFrom);
        if (!input.Confirmed || paidAccount is null || input.PaymentDate is not DateOnly paid ||
            paid > today || paid.Year < today.Year - 2)
            return (Result.Invalid, null);
        var doc = await scope.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id && d.Revision == input.Revision &&
            d.ExcludedAt == null && d.Status == "reviewed" && d.PostingJson != null && d.Currency == "SEK", ct);
        if (doc is null) return (Result.NotFound, null);
        if ((await Booked(db, doc.OrganizationId, ct)).ContainsKey(doc.Id)) return (Result.AlreadyBooked, null);

        JsonObject? posting;
        try { posting = JsonNode.Parse(doc.PostingJson!) as JsonObject; } catch (JsonException) { posting = null; }
        List<ExpenseDraftLine>? approved = null;
        try { approved = posting?["lines"]?.Deserialize<List<ExpenseDraftLine>>(JsonOptions); } catch (JsonException) { }
        var lines = approved is null ? null
            : DocumentVerificationPolicy.WithPayment(approved, posting!["paymentAccount"]?.GetValue<string>(), paidAccount);
        if (lines is null) return (Result.Unsupported, null);

        posting!["paymentAccount"] = paidAccount;
        posting["paymentDate"] = paid.ToString("yyyy-MM-dd");
        posting["lines"] = JsonSerializer.SerializeToNode(lines, JsonOptions);
        posting["paymentConfirmedBy"] = actor;
        posting["paymentConfirmedAt"] = now;
        var json = posting.ToJsonString();
        var category = DocumentAssessment.ReadHint(doc)?.Category;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var changed = await scope.Where(d => d.Id == id && d.Revision == input.Revision && d.Status == "reviewed" &&
                d.PostingJson == doc.PostingJson && d.ExcludedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.PostingJson, json).SetProperty(d => d.Revision, Guid.NewGuid()), ct);
        if (changed != 1) return (Result.NotFound, null);
        var outcome = await DocumentVerificationWriter.ApplyAsync(db, new(doc.OrganizationId, doc.Id, doc.Kind, doc.DocumentDate,
            doc.Supplier, category is null ? null : ExpenseCategoryPolicy.ManualLabels.GetValueOrDefault(category),
            lines, paidAccount, paid, actor, agency, "payment_confirmed"), now, ct);
        if (outcome.Result is not DocumentVerificationWriter.Result.Registered)
            return (outcome.Result == DocumentVerificationWriter.Result.PeriodLocked ? Result.PeriodLocked : Result.Unsupported, null);
        await tx.CommitAsync(ct);
        return (Result.Booked, outcome.Number);
    }

    internal static IResult Response((Result Result, long? Number) r) => r.Result switch
    {
        Result.Booked => Results.Ok(new { number = r.Number, message = $"Betalningen är registrerad och underlaget är bokfört som verifikation {r.Number}." }),
        Result.Invalid => Results.BadRequest(new { message = "Ange betaldatum (inte i framtiden) och varifrån det betalades." }),
        Result.AlreadyBooked => Results.Conflict(new { message = "Underlaget är redan bokfört." }),
        Result.PeriodLocked => Results.Conflict(new { message = "Månaden för betaldatumet är stängd. Kontakta Taxora." }),
        Result.Unsupported => Results.Conflict(new { message = "Underlaget kan inte bokföras automatiskt. Kontakta din byrå eller Taxora." }),
        _ => Results.Conflict(new { message = "Underlaget har ändrats. Uppdatera sidan." })
    };
}
