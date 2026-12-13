using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;
using Taxora.Application.Accounting;

namespace Taxora.Api.Accounting;

public static class AccountingJournalEndpoints
{
    // Match the existing single-organization customer portal boundary. Do not
    // accept organization or actor identifiers from the browser. Agency access
    // requires a separate active-client authorization path.
    public static void MapAccountingJournalEndpoints(this WebApplication app)
    {
        app.MapGet("/api/accounting-journal", async (int year, int? month, long? after, int? pageSize,
            HttpContext http, TaxoraDb db, GetAccountingJournal journal, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor))
                return Results.StatusCode(403);
            var memberships = await db.OrganizationMembers.AsNoTracking().Where(m => m.UserId == actor)
                .Take(2).ToListAsync(ct);
            if (memberships.Count != 1 || memberships[0].Role is not ("owner" or "admin" or "viewer"))
                return Results.StatusCode(403);

            var result = await journal.ExecuteAsync(new(memberships[0].OrganizationId, actor, year, month,
                after ?? 0, pageSize ?? 50), ct);
            return result.Error switch
            {
                AccountingJournalError.None => Results.Ok(result.Page),
                AccountingJournalError.InvalidRequest => Results.BadRequest(new { code = "invalid_journal_filter" }),
                AccountingJournalError.NotAuthorized => Results.StatusCode(403),
                _ => Results.Problem(statusCode: 500, title: "Journal could not be verified")
            };
        }).RequireAuthorization();
    }
}
