using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;

namespace Taxora.Api.Accounting.Ledger;

public static class LedgerPreviewEndpoints
{
    private sealed record Scope(Guid User, Guid Organization);
    private const string ScopeKey = "Taxora.Ledger.Preview.Scope";
    private static Scope Owner(HttpContext http) => (Scope)http.Items[ScopeKey]!;

    public static void MapLedgerPreviewEndpoints(this WebApplication app)
    {
        // No production or staging posting in this increment, even with flag set.
        if (!app.Environment.IsDevelopment() || !app.Configuration.GetValue<bool>("Ledger:EnableLocalPreview")) return;
        var group = app.MapGroup("/api/ledger-preview").RequireAuthorization();
        group.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            http.Response.Headers.CacheControl = "no-store";
            var db = http.RequestServices.GetRequiredService<TaxoraDb>();
            if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var user))
                return Results.Unauthorized();
            var ct = http.RequestAborted;
            var members = await db.OrganizationMembers.AsNoTracking().Where(m => m.UserId == user).Take(2).ToListAsync(ct);
            if (members.Count != 1 || members[0].Role != "owner" ||
                !await db.Organizations.AnyAsync(o => o.Id == members[0].OrganizationId && o.LegalForm == "sole_proprietorship", ct))
                return Results.Forbid();
            // Require explicit local allowlist as well; do not use this with customer data.
            var config = http.RequestServices.GetRequiredService<IConfiguration>();
            if (!(config["Ledger:PreviewUserIds"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(s => Guid.TryParse(s, out var allowed) && allowed == user)) return Results.Forbid();
            if (!HttpMethods.IsGet(http.Request.Method) &&
                !await http.RequestServices.GetRequiredService<IAntiforgery>().IsRequestValidAsync(http))
                return Results.BadRequest(new { code = "csrf_required" });
            http.Items[ScopeKey] = new Scope(user, members[0].OrganizationId);
            return await next(context);
        });
        group.MapPost("/years/{year:int}", (int year, YearInput input, HttpContext http, TaxoraDb db, CancellationToken ct) =>
            LedgerPreviewService.SetupAsync(db, Owner(http).Organization, year, input, ct)).RequireRateLimiting("profile-update");
        group.MapGet("/documents/{id:guid}", async (Guid id, HttpContext http, TaxoraDb db, CancellationToken ct) =>
        {
            var org = Owner(http).Organization;
            var doc = await db.AccountingDocuments.AsNoTracking().Where(d => d.Id == id && d.OrganizationId == org && d.ExcludedAt == null)
                .Select(d => new { d.Id, d.Revision, d.Kind, d.AnalysisState, d.PostingHintState,
                    d.DocumentDate, d.Supplier, d.Currency, d.GrossAmount, d.VatAmount }).SingleOrDefaultAsync(ct);
            return doc is null ? Results.NotFound() : Results.Ok(doc);
        });
        group.MapPost("/documents/{id:guid}/post", (Guid id, ReceiptPostInput input, HttpContext http,
            TaxoraDb db, IAccountingObjectStore store, CancellationToken ct) =>
            LedgerPreviewService.PostAsync(db, store, Owner(http).Organization, Owner(http).User, id, input, ct))
            .RequireRateLimiting("profile-update");
        group.MapPost("/vouchers/{id:guid}/reverse", (Guid id, ReversalInput input, HttpContext http, TaxoraDb db, CancellationToken ct) =>
            LedgerPreviewService.ReverseAsync(db, Owner(http).Organization, Owner(http).User, id, input, ct))
            .RequireRateLimiting("profile-update");
        group.MapGet("/years/{year:int}/journal", async (int year, int? offset, int? limit, HttpContext http, TaxoraDb db, CancellationToken ct) =>
            Results.Ok(await LedgerReadService.JournalAsync(db, Owner(http).Organization, year, offset ?? 0, limit ?? 100, ct)));
        group.MapGet("/years/{year:int}/accounts/{account}", async (int year, string account, int? offset, int? limit,
            HttpContext http, TaxoraDb db, CancellationToken ct) =>
            Results.Ok(await LedgerReadService.GeneralLedgerAsync(db, Owner(http).Organization, year, account, offset ?? 0, limit ?? 100, ct)));
    }
}
