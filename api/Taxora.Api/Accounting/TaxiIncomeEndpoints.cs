using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;
using Taxora.Application.Accounting;

namespace Taxora.Api.Accounting;

public static class TaxiIncomeEndpoints
{
    public static void MapTaxiIncomeEndpoints(this WebApplication app)
    {
        app.MapGet("/api/accounting/taxi-income-overview", async (DateOnly month,
            HttpContext http, IConfiguration config, TaxoraDb db, GetTaxiIncomeOverview overview,
            CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store, private";
            if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor))
                return Results.StatusCode(403);
            var memberships = await db.OrganizationMembers.AsNoTracking().Where(m => m.UserId == actor)
                .Take(2).ToListAsync(ct);
            if (memberships.Count != 1 || memberships[0].Role is not ("owner" or "admin" or "viewer"))
                return Results.StatusCode(403);
            var org = memberships[0].OrganizationId;
            // Independent, default-off read pilot. No writer is registered.
            if (!config.GetValue<bool>("CashAccounting:TaxiIncomeReadEnabled") ||
                string.IsNullOrWhiteSpace(config["Staging:PreviewPassword"]) ||
                !Guid.TryParse(config["CashAccounting:PreviewOrganizationId"], out var pilot) || pilot != org)
                return Results.NotFound();
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(
                DateTimeOffset.UtcNow, "Europe/Stockholm").DateTime);
            if (month.Year < today.Year - 2 || month > today || month.Day != 1)
                return Results.BadRequest();
            var result = await overview.ExecuteAsync(new(org, actor, month), ct);
            return result.Error switch
            {
                TaxiIncomeOverviewError.None when result.Overview != null => Results.Ok(result.Overview),
                TaxiIncomeOverviewError.NotAuthorized => Results.StatusCode(403),
                TaxiIncomeOverviewError.InvalidRequest => Results.BadRequest(),
                TaxiIncomeOverviewError.TooManySources => Results.UnprocessableEntity(new { code = "too_many_income_sources" }),
                _ => Results.Problem(statusCode: 500, title: "Taxi income overview unavailable")
            };
        }).RequireAuthorization();
    }
}
