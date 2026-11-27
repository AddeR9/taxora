using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Data;

namespace Taxora.Api.Accounting.Ledger;

public sealed record ReceiptPostInput(Guid Revision, DateOnly DocumentDate, DateOnly PaidOn, string Category,
    decimal Gross, decimal DeductibleVat, string PaymentReference, bool Confirmed);
public sealed record ReversalInput(DateOnly PostingDate, string Reason);
public sealed record YearInput(bool ConfirmSoleTraderCashMethodAndK1);
internal sealed class VoucherRef
{
    public Guid Id { get; set; }
    public long Number { get; set; }
    public DateOnly PostingDate { get; set; }
    public DateOnly DocumentDate { get; set; }
    public Guid DocumentId { get; set; }
    public Guid DocumentRevision { get; set; }
    public required string SourceSha256 { get; set; }
}
internal sealed class YearState { public DateOnly? LockedThrough { get; set; } }

// Local preview only: manual payment evidence, not a verified bank reconciliation.
internal static class LedgerPreviewService
{
    private static readonly (string Code, string Name)[] Accounts =
    [
        ("1930", "Företagskonto"), ("2641", "Debiterad ingående moms"),
        ("5611", "Drivmedel"), ("5612", "Försäkring och skatt för personbilar"),
        ("5613", "Reparation och underhåll"), ("5616", "Trängselskatt")
    ];

    private static IResult Error(string code) => Results.Conflict(new { code });
    private static bool ValidText(string? value, int max) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= max && !value.Any(char.IsControl);
    private static DateOnly Today() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(
        DateTimeOffset.UtcNow, "Europe/Stockholm").DateTime);

    public static async Task<IResult> SetupAsync(TaxoraDb db, Guid org, int year, YearInput input, CancellationToken ct)
    {
        if (!input.ConfirmSoleTraderCashMethodAndK1 || year < 1900 || year > 9999)
            return Results.BadRequest(new { code = "eligibility_confirmation_required" });
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "LedgerFiscalYears" ("OrganizationId","Year","ChartVersion")
            VALUES ({org},{year},'taxora-preview-receipt-v1') ON CONFLICT DO NOTHING
            """, ct);
        foreach (var (code, name) in Accounts)
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "LedgerAccounts" ("OrganizationId","Year","Code","Name")
                VALUES ({org},{year},{code},{name}) ON CONFLICT DO NOTHING
                """, ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { year, preview = true, chartVersion = "taxora-preview-receipt-v1" });
    }

    private static async Task<YearState?> LockYear(TaxoraDb db, Guid org, int year, CancellationToken ct)
    {
        var rows = await db.Database.SqlQuery<YearState>($"""
            SELECT "LockedThrough" FROM "LedgerFiscalYears"
            WHERE "OrganizationId" = {org} AND "Year" = {year} FOR UPDATE
            """).ToListAsync(ct);
        return rows.SingleOrDefault();
    }

    private static async Task<long> NextNumber(TaxoraDb db, Guid org, int year, CancellationToken ct)
    {
        var numbers = await db.Database.SqlQuery<long>($"""
            SELECT coalesce(max("Number"),0)+1 AS "Value" FROM "LedgerVouchers"
            WHERE "OrganizationId" = {org} AND "Year" = {year}
            """).ToListAsync(ct);
        return numbers.Single();
    }

    private static async Task<bool> IsOwner(TaxoraDb db, Guid org, Guid user, CancellationToken ct) =>
        await db.OrganizationMembers.AnyAsync(m => m.OrganizationId == org && m.UserId == user && m.Role == "owner", ct);

    public static async Task<IResult> PostAsync(TaxoraDb db, IAccountingObjectStore store, Guid org, Guid user,
        Guid documentId, ReceiptPostInput input, CancellationToken ct)
    {
        if (!ValidText(input.PaymentReference, 200) || input.PaidOn > Today())
            return Results.BadRequest(new { code = "payment_evidence_required" });
        var year = input.PaidOn.Year;
        var result = ReceiptDraftFactory.Create(new ConfirmedReceipt(org, documentId, input.Revision,
            input.DocumentDate, input.PaidOn, year, "SEK", input.Category, input.Gross, input.DeductibleVat,
            input.Confirmed, input.Confirmed));
        if (result.Draft is not { } draft) return Results.BadRequest(new { code = result.ErrorCode });

        var doc = await db.AccountingDocuments.AsNoTracking().SingleOrDefaultAsync(d => d.Id == documentId &&
            d.OrganizationId == org && d.ExcludedAt == null, ct);
        if (doc is null) return Results.NotFound();
        if (doc.Revision != input.Revision || doc.Kind != "receipt" ||
            doc.AnalysisState is "queued" or "processing" || doc.PostingHintState is "queued" or "processing")
            return Error("source_not_ready_or_changed");
        if (!store.IsConfigured) return Results.StatusCode(503);
        var bytes = await store.ReadAsync(doc.ObjectKey, ct);
        if (bytes.LongLength != doc.ByteLength || Convert.ToHexString(SHA256.HashData(bytes)) != doc.Sha256)
            return Error("source_integrity_failed");

        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var state = await LockYear(db, org, year, ct);
            if (state is null) return Error("fiscal_year_missing");
            if (state.LockedThrough is {} locked && input.PaidOn <= locked) return Error("period_locked");
            if (!await IsOwner(db, org, user, ct)) return Results.Forbid();
            var id = Guid.NewGuid();
            var number = await NextNumber(db, org, year, ct);
            var evidence = JsonSerializer.Serialize(new { preview = true, manualConfirmation = true,
                currency = "SEK", input.Gross, input.DeductibleVat, input.Category,
                paymentReference = input.PaymentReference.Trim(), originalByteLength = doc.ByteLength });
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "LedgerVouchers" ("Id","OrganizationId","Year","Number","PostingDate","DocumentDate",
                    "DocumentId","DocumentRevision","SourceSha256","RuleVersion","PostedByUserId","Evidence")
                VALUES ({id},{org},{year},{number},{draft.PostingDate},{draft.DocumentDate},{documentId},
                    {draft.DocumentRevision},{doc.Sha256},{draft.RuleVersion},{user},CAST({evidence} AS jsonb))
                """, ct);
            // Lock taken by the database header guard; check state again under that lock.
            var ready = await db.AccountingDocuments.AnyAsync(d => d.Id == documentId && d.OrganizationId == org &&
                d.Revision == input.Revision && d.AnalysisState != "queued" && d.AnalysisState != "processing" &&
                d.PostingHintState != "queued" && d.PostingHintState != "processing", ct);
            if (!ready) return Error("source_not_ready_or_changed");
            for (int i = 0; i < draft.Lines.Count; i++)
            {
                var line = draft.Lines[i];
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO "LedgerVoucherLines" ("OrganizationId","Year","VoucherId","LineNumber","Account","Debit","Credit")
                    VALUES ({org},{year},{id},{i + 1},{line.Account},{line.Debit},{line.Credit})
                    """, ct);
            }
            await Seal(db, id, org, ct);
            await tx.CommitAsync(ct);
            return Results.Ok(new { voucherId = id, number, year, preview = true });
        }
        catch (PostgresException ex) when (ex.SqlState is "23505" or "23514" or "23503")
        { return Error(ex.SqlState == "23505" ? "duplicate_voucher" : "ledger_constraint_rejected"); }
    }

    private static Task<int> Seal(TaxoraDb db, Guid id, Guid org, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "LedgerVouchers" SET "Sealed" = true WHERE "Id" = {id} AND "OrganizationId" = {org}
            """, ct);

    public static async Task<IResult> ReverseAsync(TaxoraDb db, Guid org, Guid user, Guid originalId,
        ReversalInput input, CancellationToken ct)
    {
        if (!ValidText(input.Reason, 400) || input.PostingDate > Today())
            return Results.BadRequest(new { code = "correction_reason_required" });
        var year = input.PostingDate.Year;
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var state = await LockYear(db, org, year, ct);
            if (state is null) return Error("fiscal_year_missing");
            if (state.LockedThrough is {} locked && input.PostingDate <= locked) return Error("period_locked");
            if (!await IsOwner(db, org, user, ct)) return Results.Forbid();
            var rows = await db.Database.SqlQuery<VoucherRef>($"""
                SELECT "Id","Number","PostingDate","DocumentDate","DocumentId","DocumentRevision","SourceSha256"
                FROM "LedgerVouchers" WHERE "Id" = {originalId} AND "OrganizationId" = {org} AND "Year" = {year}
                AND "Sealed" AND "ReversesVoucherId" IS NULL
                """).ToListAsync(ct);
            var original = rows.SingleOrDefault();
            if (original is null) return Results.NotFound();
            if (input.PostingDate < original.PostingDate) return Error("invalid_correction_date");
            var id = Guid.NewGuid();
            var number = await NextNumber(db, org, year, ct);
            var evidence = JsonSerializer.Serialize(new { preview = true, reason = input.Reason.Trim() });
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "LedgerVouchers" ("Id","OrganizationId","Year","Number","PostingDate","DocumentDate",
                    "DocumentId","DocumentRevision","SourceSha256","RuleVersion","PostedByUserId","Evidence","ReversesVoucherId")
                VALUES ({id},{org},{year},{number},{input.PostingDate},{original.DocumentDate},{original.DocumentId},
                    {original.DocumentRevision},{original.SourceSha256},'reversal-v1',{user},CAST({evidence} AS jsonb),{originalId})
                """, ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "LedgerVoucherLines" ("OrganizationId","Year","VoucherId","LineNumber","Account","Debit","Credit")
                SELECT "OrganizationId","Year",{id},"LineNumber","Account","Credit","Debit"
                FROM "LedgerVoucherLines" WHERE "VoucherId" = {originalId} AND "OrganizationId" = {org} AND "Year" = {year}
                """, ct);
            await Seal(db, id, org, ct);
            await tx.CommitAsync(ct);
            return Results.Ok(new { voucherId = id, number, year, reversesVoucherId = originalId, preview = true });
        }
        catch (PostgresException ex) when (ex.SqlState is "23505" or "23514" or "23503")
        { return Error(ex.SqlState == "23505" ? "already_reversed" : "ledger_constraint_rejected"); }
    }
}
