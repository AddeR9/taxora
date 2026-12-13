using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;
using Taxora.Application.Accounting;

namespace Taxora.Api.Accounting;

public static class ExpenseDecisionEndpoints
{
    // Independent, read-only staging gate. Enabling the decision read must
    // never enable payment or journal writes.
    public static void MapExpenseDecisionEndpoints(this WebApplication app)
    {
        app.MapGet("/api/accounting/expense-decisions", async ([FromQuery] Guid[] documentIds,
            HttpContext http, IConfiguration config, TaxoraDb db, GetExpenseDecisionOverview overview,
            CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl="no-store";
            if(!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier),out var actor))
                return Results.StatusCode(403);
            var memberships=await db.OrganizationMembers.AsNoTracking().Where(m=>m.UserId==actor)
                .Take(2).ToListAsync(ct);
            if(memberships.Count!=1 || memberships[0].Role is not ("owner" or "admin" or "viewer"))
                return Results.StatusCode(403);
            var org=memberships[0].OrganizationId;
            if(!config.GetValue<bool>("CashAccounting:DecisionReadEnabled") ||
                string.IsNullOrWhiteSpace(config["Staging:PreviewPassword"]) ||
                !Guid.TryParse(config["CashAccounting:PreviewOrganizationId"],out var pilot) || pilot!=org)
                return Results.NotFound();
            var result=await overview.ExecuteAsync(new(org,actor,documentIds),ct);
            return result.Error switch
            {
                CashExpenseReadinessError.None when result.Overview is not null=>Results.Ok(result.Overview),
                CashExpenseReadinessError.InvalidRequest=>Results.BadRequest(new {code="invalid_document_selection"}),
                CashExpenseReadinessError.NotAuthorized=>Results.StatusCode(403),
                _=>Results.Problem(statusCode:500,title:"Expense decisions unavailable")
            };
        }).RequireAuthorization();
    }
}
