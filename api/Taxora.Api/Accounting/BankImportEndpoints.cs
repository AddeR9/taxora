using System.Data;
using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Data;

namespace Taxora.Api.Accounting;

public static class BankImportEndpoints
{
    public sealed record AccountInput(string? Label, string? Kind, bool Confirmed);
    public sealed record ImportInput(Guid AccountId, DateOnly PeriodStart, DateOnly PeriodEnd, string? Csv, bool Confirmed);
    private static async Task<(Guid User, Guid Organization)?> Owner(HttpContext http, TaxoraDb db, CancellationToken ct)
    {
        if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var user)) return null;
        var memberships = await db.OrganizationMembers.AsNoTracking().Where(m => m.UserId == user).Take(2).ToListAsync(ct);
        if (memberships.Count != 1 || memberships[0].Role is not ("owner" or "admin")) return null;
        return (user, memberships[0].OrganizationId);
    }
    private static object AccountDto(BankImportAccount a) => new { a.Id, a.Label, a.Kind, currency = "SEK" };
    private static object BatchDto(BankImportBatch b, bool alreadyImported = false) => new {
        b.Id, b.AccountId, b.PeriodStart, b.PeriodEnd, b.RowCount, b.CreatedAt, currency = "SEK", alreadyImported
    };
    private static bool Retryable(PostgresException e) => e.SqlState is "23505" or "40001" or "40P01";

    public static void MapBankImportEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/bank-import").RequireAuthorization();
        api.MapGet("/accounts", async (HttpContext http, TaxoraDb db, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.StatusCode(403);
            var rows = await db.BankImportAccounts.AsNoTracking().Where(a => a.OrganizationId == owner.Value.Organization)
                .OrderBy(a => a.Label).ToListAsync(ct);
            return Results.Ok(rows.Select(AccountDto));
        });
        api.MapPost("/accounts", async (AccountInput input, HttpContext http, TaxoraDb db, IAntiforgery csrf, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.StatusCode(403);
            if (!await csrf.IsRequestValidAsync(http) || !input.Confirmed) return Results.BadRequest();
            var label = input.Label?.Trim();
            if (label is not { Length: > 0 and <= 80 } || label.Any(char.IsControl) ||
                input.Kind is not ("business" or "private" or "mixed")) return Results.BadRequest();
            var normalized = label.ToUpperInvariant();
            if (normalized.Length > 80) return Results.BadRequest();
            var account = new BankImportAccount { OrganizationId = owner.Value.Organization, CreatedByUserId = owner.Value.User,
                Label = label, NormalizedLabel = normalized, Kind = input.Kind };
            db.BankImportAccounts.Add(account);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: "23505" })
            { return Results.Conflict(new { code = "account_label_exists" }); }
            return Results.Ok(AccountDto(account));
        }).RequireRateLimiting("profile-update");

        api.MapGet("/accounts/{accountId:guid}/batches", async (Guid accountId, HttpContext http, TaxoraDb db, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.StatusCode(403);
            if (!await db.BankImportAccounts.AnyAsync(a => a.Id == accountId && a.OrganizationId == owner.Value.Organization, ct))
                return Results.NotFound();
            var batches = await db.BankImportBatches.AsNoTracking().Where(b => b.AccountId == accountId)
                .OrderByDescending(b => b.PeriodEnd).ToListAsync(ct);
            return Results.Ok(batches.Select(b => BatchDto(b)));
        });
        api.MapPost("/batches", async (ImportInput input, HttpContext http, TaxoraDb db, IAntiforgery csrf, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.StatusCode(403);
            if (!await csrf.IsRequestValidAsync(http) || !input.Confirmed) return Results.BadRequest();
            if (!await db.BankImportAccounts.AnyAsync(a => a.Id == input.AccountId && a.OrganizationId == owner.Value.Organization, ct))
                return Results.NotFound();
            var parsed = BankCsvImport.Parse(input.Csv, input.PeriodStart, input.PeriodEnd, DateOnly.FromDateTime(DateTime.UtcNow));
            if (parsed.Error is not null) return Results.BadRequest(new { code = parsed.Error });
            try
            {
                // Serializable read/write prevents two simultaneous overlapping imports from both committing.
                await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                var existing = await db.BankImportBatches.AsNoTracking().FirstOrDefaultAsync(b =>
                    b.AccountId == input.AccountId && b.Fingerprint == parsed.Fingerprint, ct);
                if (existing is not null) return Results.Ok(BatchDto(existing, true));
                if (await db.BankImportBatches.AnyAsync(b => b.AccountId == input.AccountId &&
                    b.PeriodStart <= input.PeriodEnd && b.PeriodEnd >= input.PeriodStart, ct))
                    return Results.Conflict(new { code = "overlapping_period_review" });
                var batch = new BankImportBatch { AccountId = input.AccountId, PeriodStart = input.PeriodStart,
                    PeriodEnd = input.PeriodEnd, Fingerprint = parsed.Fingerprint!, OriginalCsv = input.Csv!,
                    RowCount = parsed.Rows.Count, CreatedByUserId = owner.Value.User };
                db.BankImportBatches.Add(batch);
                db.BankImportTransactions.AddRange(parsed.Rows.Select((r, i) => new BankImportTransaction {
                    BatchId = batch.Id, RowNumber = i + 1, BookingDate = r.BookingDate, Description = r.Description, Amount = r.Amount
                }));
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return Results.Ok(BatchDto(batch));
            }
            catch (PostgresException e) when (Retryable(e))
            { return Results.Conflict(new { code = "import_conflict_retry" }); }
            catch (DbUpdateException e) when (e.InnerException is PostgresException pg && Retryable(pg))
            { return Results.Conflict(new { code = "import_conflict_retry" }); }
        }).RequireRateLimiting("profile-update").WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(8_000_000));

        api.MapGet("/batches/{batchId:guid}/transactions", async (Guid batchId, HttpContext http, TaxoraDb db, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var owner = await Owner(http, db, ct);
            if (owner is null) return Results.StatusCode(403);
            var authorized = await (from b in db.BankImportBatches join a in db.BankImportAccounts on b.AccountId equals a.Id
                where b.Id == batchId && a.OrganizationId == owner.Value.Organization select b.Id).AnyAsync(ct);
            if (!authorized) return Results.NotFound();
            var rows = await db.BankImportTransactions.AsNoTracking().Where(r => r.BatchId == batchId)
                .OrderBy(r => r.RowNumber).ToListAsync(ct);
            return Results.Ok(rows.Select(r => new { r.Id, r.RowNumber, r.BookingDate, r.Description, r.Amount,
                currency = "SEK", suggestion = BankMerchantRules.Suggest(r.Description, r.Amount) }));
        });
    }
}
