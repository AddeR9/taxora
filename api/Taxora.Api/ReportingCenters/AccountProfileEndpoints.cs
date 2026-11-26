using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;
using Taxora.Api.Organizations;

namespace Taxora.Api.ReportingCenters;

public sealed record AccountProfileUpdate(string? CompanyName, string? FirstName, string? LastName, string? PhoneNumber, string? OrganizationNumber);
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

    private const string Placeholder = "Åkeri – komplettera företagsuppgifter";
    private static bool ValidPhone(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 32) return false;
        var compact = string.Concat(value.Where(c => c != ' ' && c != '-' && c != '(' && c != ')'));
        return System.Text.RegularExpressions.Regex.IsMatch(compact, @"^\+?[0-9]{7,15}$");
    }

    private static bool ValidOrganizationNumber(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return true;
        var digits = value.Trim().Replace("-", "");
        if (digits.Length != 10 || !digits.All(c => c is >= '0' and <= '9')) return false;
        var sum = digits.Select((c, i) => (c - '0') * (i % 2 == 0 ? 2 : 1))
            .Sum(n => n / 10 + n % 10);
        return sum % 10 == 0;
    }

    public static bool IsComplete(TaxoraUser user) =>
        ValidText(user.FirstName, 80) && ValidText(user.LastName, 80) &&
        ValidText(user.ProfileCompanyName, 160) && user.ProfileCompanyName != Placeholder &&
        ValidPhone(user.PhoneNumber);

    private static object Profile(TaxoraUser user, string? company, string? number, bool canEditCompany, bool complete) =>
        new { user.Email, user.FirstName, user.LastName, user.PhoneNumber,
            companyName = company == Placeholder ? "" : company ?? "",
            organizationNumber = number, canEditCompany, complete };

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
            http.Response.Headers.CacheControl = "no-store";
            if (http.Request.Query["portal"] == "agency")
            {
                var firms = await (from agencyMember in db.AgencyMembers.AsNoTracking()
                    join agencyFirm in db.AccountingAgencies.AsNoTracking() on agencyMember.AgencyId equals agencyFirm.Id
                    where agencyMember.UserId == userId.Value
                    select new { agencyFirm.Name, agencyFirm.OrganizationNumber }).Take(2).ToListAsync(ct);
                var firm = firms.Count == 1 ? firms[0] : null;
                return Results.Ok(Profile(user, user.ProfileCompanyName ?? firm?.Name,
                    user.ProfileCompanyName is null ? firm?.OrganizationNumber : user.ProfileOrganizationNumber, true, IsComplete(user)));
            }

            var memberships = await Memberships(db, userId.Value, ct);
            if (memberships.Count > 1)
                return Results.Conflict(new { message = "Välj vilket åkeri du vill hantera." });
            var member = memberships.SingleOrDefault();
            var org = member is null ? null : await db.Organizations.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == member.OrganizationId, ct);
            if (member is not null && org is null)
                return Results.Conflict(new { message = "Åkeriet kunde inte hittas." });
            var canEdit = member is null || member.Role is "owner" or "admin";
            return Results.Ok(Profile(user, org?.DisplayName, org?.OrganizationNumber, canEdit,
                IsComplete(user) && org is not null && ValidText(org.DisplayName, 160) && org.DisplayName != Placeholder));
        });

        api.MapPut("/profile", async (
            AccountProfileUpdate input, HttpContext http, IAntiforgery antiforgery,
            TaxoraDb db, CancellationToken ct) =>
        {
            if (!await antiforgery.IsRequestValidAsync(http))
                return Results.BadRequest(new { message = "Uppdatera sidan och försök igen." });
            var userId = CurrentUser(http);
            if (userId is null) return Results.Unauthorized();
            if (!ValidText(input.CompanyName, 160) || input.CompanyName!.Trim() == Placeholder ||
                !ValidText(input.FirstName, 80) || !ValidText(input.LastName, 80) ||
                !ValidPhone(input.PhoneNumber))
                return Results.BadRequest(new { message = "Kontrollera företagsnamn, förnamn, efternamn, telefonnummer och eventuellt organisationsnummer." });

            var user = await db.Users.FirstOrDefaultAsync(x => x.Id == userId.Value, ct);
            if (user is null) return Results.Unauthorized();
            var company = input.CompanyName!.Trim();
            var number = string.IsNullOrWhiteSpace(input.OrganizationNumber) ? null : input.OrganizationNumber.Trim();
            var isAgency = http.Request.Query["portal"] == "agency";
            var canEdit = true;
            if (isAgency && !ValidOrganizationNumber(number))
                return Results.BadRequest(new { message = "Kontrollera organisationsnumret." });
            if (!isAgency)
            {
                var orgId = await TaxiOrganizationProvisioning.EnsureSingleOrganizationAsync(db, userId.Value, ct);
                if (orgId is null)
                    return Results.Conflict(new { message = "Välj vilket åkeri du vill administrera." });
                // Provisioning can clear the tracker after a concurrent insert.
                user = await db.Users.FirstOrDefaultAsync(x => x.Id == userId.Value, ct);
                if (user is null) return Results.Unauthorized();
                var org = await db.Organizations.FirstOrDefaultAsync(x => x.Id == orgId.Value, ct);
                if (org is null) return Results.Conflict(new { message = "Åkeriet kunde inte hittas." });
                canEdit = await db.OrganizationMembers.AnyAsync(m => m.UserId == userId.Value &&
                    m.OrganizationId == orgId.Value && (m.Role == "owner" || m.Role == "admin"), ct);
                if (canEdit)
                {
                    if (!ValidOrganizationNumber(number))
                        return Results.BadRequest(new { message = "Kontrollera organisationsnumret." });
                    org.DisplayName = company;
                    org.OrganizationNumber = number;
                }
                else
                {
                    if (!ValidText(org.DisplayName, 160) || org.DisplayName == Placeholder)
                        return Results.Conflict(new { message = "Be företagets administratör komplettera företagsuppgifterna." });
                    company = org.DisplayName;
                    number = org.OrganizationNumber;
                }
            }
            // Agency contact details do not rename or verify the legal agency record.
            user.FirstName = input.FirstName!.Trim();
            user.LastName = input.LastName!.Trim();
            user.PhoneNumber = input.PhoneNumber!.Trim();
            user.ProfileCompanyName = company;
            if (isAgency) user.ProfileOrganizationNumber = number;
            await db.SaveChangesAsync(ct);
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(Profile(user, company, number, canEdit, IsComplete(user)));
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
                    canPrepareConnection = false,
                    status = center.Id == "akarnet" ? "manual_upload" : "not_available",
                    connected = false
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
                    ? "Åkarnet är valt. Ladda upp rapporten under bokföringsunderlag."
                    : "Novacab är valt. Stöd för rapportimport kommer senare."
            });
        }).RequireRateLimiting("profile-update");
    }
}
