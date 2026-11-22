using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;
using Taxora.Api.Organizations;

namespace Taxora.Api.ReportingCenters;

public sealed record AccountProfileUpdate(string? CompanyName, string? FirstName, string? LastName);
public sealed record ReportingCenterChoice(string? ProviderId);

public static class AccountProfileEndpoints
{
    // UI catalog only. Novacab is not an operational integration yet.
    private static readonly (string Id, string Name, string Description)[] Centers =
    [
        ("akarnet", "Åkarnet", "Bokföringsunderlag från Åkarnet"),
        ("novacab", "Novacab", "Planerad integration")
    ];

    private static Guid? CurrentUser(HttpContext http) =>
        Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    private static bool ValidText(string? text, int maximum) =>
        !string.IsNullOrWhiteSpace(text) &&
        text.Trim().Length <= maximum &&
        !text.Any(char.IsControl);

    // No implicit organization selection when the user belongs to multiple firms.
    private static Task<List<OrganizationMember>> Memberships(
        TaxoraDb db, Guid userId, CancellationToken ct) =>
        db.OrganizationMembers.AsNoTracking()
            .Where(x => x.UserId == userId)
            .Take(2)
            .ToListAsync(ct);

    public static void MapProfileAndCenterEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/account").RequireAuthorization();

        api.MapGet("/profile", async (HttpContext http, TaxoraDb db, CancellationToken ct) =>
        {
            var userId = CurrentUser(http);
            if (userId is null) return Results.Unauthorized();

            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId.Value, ct);
            if (user is null) return Results.Unauthorized();
            var memberships = await Memberships(db, userId.Value, ct);
            if (memberships.Count > 1)
                return Results.Conflict(new { message = "Välj vilket åkeri du vill hantera." });

            Organization? org = null;
            if (memberships.Count == 1)
            {
                org = await db.Organizations.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == memberships[0].OrganizationId, ct);
                if (org is null) return Results.Conflict(new { message = "Åkeriet kunde inte hittas." });
            }

            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new
            {
                user.Email,
                user.FirstName,
                user.LastName,
                companyName = org?.DisplayName == "Åkeri – komplettera företagsuppgifter"
                    ? "" : org?.DisplayName ?? ""
            });
        });

        api.MapPut("/profile", async (
            AccountProfileUpdate input, HttpContext http, IAntiforgery antiforgery,
            TaxoraDb db, CancellationToken ct) =>
        {
            if (!await antiforgery.IsRequestValidAsync(http))
                return Results.BadRequest(new { message = "Uppdatera sidan och försök igen." });
            var userId = CurrentUser(http);
            if (userId is null) return Results.Unauthorized();
            if (!ValidText(input.CompanyName, 160) ||
                !ValidText(input.FirstName, 80) || !ValidText(input.LastName, 80))
                return Results.BadRequest(new { message = "Ange bolagsnamn (max 160 tecken), förnamn och efternamn (max 80 tecken vardera)." });

            var user = await db.Users.FirstOrDefaultAsync(x => x.Id == userId.Value, ct);
            if (user is null) return Results.Unauthorized();
            var orgId = await TaxiOrganizationProvisioning.EnsureSingleOrganizationAsync(db, userId.Value, ct);
            if (orgId is null)
                return Results.Conflict(new { message = "Välj vilket åkeri du vill administrera." });
            var authorized = await db.OrganizationMembers.AnyAsync(m =>
                m.UserId == userId.Value && m.OrganizationId == orgId.Value &&
                (m.Role == "owner" || m.Role == "admin"), ct);
            if (!authorized) return Results.Forbid();

            var org = await db.Organizations.FirstOrDefaultAsync(x => x.Id == orgId.Value, ct);
            if (org is null) return Results.Conflict(new { message = "Åkeriet kunde inte hittas." });
            user.FirstName = input.FirstName!.Trim();
            user.LastName = input.LastName!.Trim();
            org.DisplayName = input.CompanyName!.Trim();
            // Self-entered company names are not legal identity verification.
            await db.SaveChangesAsync(ct);
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new { user.Email, user.FirstName, user.LastName, companyName = org.DisplayName });
        }).RequireRateLimiting("profile-update");

        api.MapGet("/reporting-centers", async (
            HttpContext http, TaxoraDb db, CancellationToken ct) =>
        {
            var userId = CurrentUser(http);
            if (userId is null) return Results.Unauthorized();
            if (!await db.Users.AnyAsync(x => x.Id == userId.Value, ct))
                return Results.Unauthorized();

            var memberships = await Memberships(db, userId.Value, ct);
            if (memberships.Count > 1)
                return Results.Conflict(new { message = "Välj vilket åkeri du vill hantera." });

            Organization? org = null;
            if (memberships.Count == 1)
            {
                org = await db.Organizations.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == memberships[0].OrganizationId, ct);
                if (org is null) return Results.Conflict(new { message = "Åkeriet kunde inte hittas." });
            }
            var connected = false;
            var status = "not_connected";
            if (org is not null)
            {
                var akarnet = await db.AkarnetConnections.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.UserId == userId.Value && x.OrganizationId == org.Id, ct);
                connected = !string.IsNullOrWhiteSpace(akarnet?.ExternalAccountKey);
                status = akarnet?.Status ?? "not_connected";
            }
            var selected = org?.SelectedReportingCenterId ?? (connected ? "akarnet" : null);
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new
            {
                selectedProviderId = selected,
                providers = Centers.Select(center => new
                {
                    id = center.Id,
                    name = center.Name,
                    description = center.Description,
                    canPrepareConnection = center.Id == "akarnet",
                    status = center.Id == "akarnet" ? status : "not_available",
                    connected = center.Id == "akarnet" && connected
                })
            });
        });

        api.MapPost("/reporting-centers/select", async (
            ReportingCenterChoice input, HttpContext http, IAntiforgery antiforgery,
            TaxoraDb db, CancellationToken ct) =>
        {
            if (!await antiforgery.IsRequestValidAsync(http))
                return Results.BadRequest(new { message = "Uppdatera sidan och försök igen." });
            var userId = CurrentUser(http);
            if (userId is null) return Results.Unauthorized();
            if (!Centers.Any(x => x.Id == input.ProviderId))
                return Results.BadRequest(new { message = "Välj en redovisningscentral i listan." });

            var orgId = await TaxiOrganizationProvisioning.EnsureSingleOrganizationAsync(db, userId.Value, ct);
            if (orgId is null)
                return Results.Conflict(new { message = "Välj vilket åkeri du vill administrera." });
            if (!await db.OrganizationMembers.AnyAsync(x =>
                x.UserId == userId.Value && x.OrganizationId == orgId.Value &&
                (x.Role == "owner" || x.Role == "admin"), ct))
                return Results.Forbid();

            var org = await db.Organizations.FirstOrDefaultAsync(x => x.Id == orgId.Value, ct);
            if (org is null) return Results.Conflict(new { message = "Åkeriet kunde inte hittas." });
            // UI preference only: NEVER overwrite existing provider identities,
            // sessions, report metadata, external bindings or agency permissions.
            org.SelectedReportingCenterId = input.ProviderId;
            await db.SaveChangesAsync(ct);
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new
            {
                selectedProviderId = org.SelectedReportingCenterId,
                message = input.ProviderId == "akarnet"
                    ? "Åkarnet är valt. Din befintliga anslutning är oförändrad."
                    : "Novacab är valt. Integrationen kommer senare. Eventuell Åkarnet-anslutning behålls."
            });
        }).RequireRateLimiting("profile-update");
    }
}
