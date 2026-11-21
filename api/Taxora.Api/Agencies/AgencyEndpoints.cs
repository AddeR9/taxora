using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Auth;
using Taxora.Api.Data;
using Taxora.Api.Organizations;

namespace Taxora.Api.Agencies;

public sealed record CreateAgencyRequest(string? Name, string? OrganizationNumber);
public sealed record SelectAgencyRequest(Guid AgencyId);
public sealed record InviteAgencyEmailRequest(string? Email);
public sealed record AcceptAgencyRequest(Guid AgencyId);

public static class AgencyEndpoints
{
    private static Guid? CurrentUser(HttpContext ctx) =>
        Guid.TryParse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    private static async Task<bool> ValidCsrf(HttpContext ctx, IAntiforgery tokens) =>
        await tokens.IsRequestValidAsync(ctx);

    public static void MapAgencyEndpoints(this WebApplication app)
    {
        var account = app.MapGroup("/api/account/agency").RequireAuthorization();
        var agency = app.MapGroup("/api/agencies").RequireAuthorization();

        // Only explicitly approved firms are offered in the directory.
        agency.MapGet("/directory", async (TaxoraDb db, CancellationToken ct) =>
        {
            var firms = await db.AccountingAgencies.AsNoTracking()
                .Where(x => x.DirectoryStatus == "approved")
                .OrderBy(x => x.Name)
                .Take(200)
                .Select(x => new { id = x.Id, name = x.Name, organizationNumber = x.OrganizationNumber })
                .ToListAsync(ct);
            return Results.Ok(firms);
        });

        // A user can create a firm profile; this does not make it a verified, listed firm.
        agency.MapPost("/create", async (CreateAgencyRequest input, HttpContext ctx,
            IAntiforgery csrf, TaxoraDb db, CancellationToken ct) =>
        {
            if (!await ValidCsrf(ctx, csrf)) return Results.BadRequest(new { message = "Uppdatera sidan och försök igen." });
            var uid = CurrentUser(ctx);
            if (uid is null) return Results.Unauthorized();
            var name = input.Name?.Trim();
            var org = input.OrganizationNumber?.Trim();
            if (string.IsNullOrWhiteSpace(name) || name.Length is < 2 or > 160 ||
                string.IsNullOrWhiteSpace(org) || org.Length > 24)
                return Results.BadRequest(new { message = "Ange byråns namn och organisationsnummer." });
            if (await db.AgencyMembers.AnyAsync(x => x.UserId == uid, ct))
                return Results.Conflict(new { message = "Du administrerar redan en redovisningsbyrå i Taxora." });

            var firm = new AccountingAgency { Name = name, OrganizationNumber = org };
            db.AccountingAgencies.Add(firm);
            db.AgencyMembers.Add(new AgencyMember { AgencyId = firm.Id, UserId = uid.Value });
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { firm.Id, firm.Name, firm.DirectoryStatus,
                message = "Byrån har skapats. Den syns i söklistan först efter separat granskning." });
        });

        agency.MapGet("/mine", async (HttpContext ctx, TaxoraDb db, CancellationToken ct) =>
        {
            var uid = CurrentUser(ctx);
            if (uid is null) return Results.Unauthorized();
            var firms = await (from member in db.AgencyMembers.AsNoTracking()
                               join firm in db.AccountingAgencies.AsNoTracking() on member.AgencyId equals firm.Id
                               where member.UserId == uid
                               select new { id = firm.Id, name = firm.Name, firm.DirectoryStatus, member.Role })
                .ToListAsync(ct);
            return Results.Ok(firms);
        });

        // A driver's currently selected firm, or pending email invitation.
        account.MapGet("", async (HttpContext ctx, TaxoraDb db, CancellationToken ct) =>
        {
            var uid = CurrentUser(ctx);
            if (uid is null) return Results.Unauthorized();
            var link = await db.AgencyClientLinks.AsNoTracking()
                .Where(x => x.CustomerUserId == uid &&
                            (x.Status == "pending_agency" || x.Status == "pending_email" || x.Status == "active"))
                .OrderByDescending(x => x.CreatedAt).FirstOrDefaultAsync(ct);
            var name = link?.AgencyId is Guid id ? await db.AccountingAgencies.AsNoTracking()
                .Where(x => x.Id == id).Select(x => x.Name).FirstOrDefaultAsync(ct) : null;
            return Results.Ok(link is null ? new { status = "none" } : (object)new
            {
                status = link.Status, linkId = link.Id, agencyName = name,
                invitedEmail = link.InvitedEmailNormalized, createdAt = link.CreatedAt
            });
        });

        // Choosing a firm sends a request. It does NOT grant access until the firm accepts.
        account.MapPost("/select", async (SelectAgencyRequest input, HttpContext ctx,
            IAntiforgery csrf, TaxoraDb db, CancellationToken ct) =>
        {
            if (!await ValidCsrf(ctx, csrf)) return Results.BadRequest(new { message = "Uppdatera sidan och försök igen." });
            var uid = CurrentUser(ctx);
            if (uid is null) return Results.Unauthorized();
            if (!await db.AccountingAgencies.AnyAsync(x => x.Id == input.AgencyId && x.DirectoryStatus == "approved", ct))
                return Results.BadRequest(new { message = "Byrån är inte tillgänglig i katalogen." });
            if (await HasCurrentLink(db, uid.Value, ct))
                return Results.Conflict(new { message = "Du har redan en byråförfrågan. Avbryt den först för att byta." });
            var orgId = await TaxiOrganizationProvisioning.EnsureSingleOrganizationAsync(db, uid.Value, ct);
            if (orgId is null)
                return Results.Conflict(new { message = "Välj vilket åkeri som ska anslutas till byrån." });
            db.AgencyClientLinks.Add(new AgencyClientLink
            {
                CustomerUserId = uid.Value, OrganizationId = orgId,
                AgencyId = input.AgencyId, Status = "pending_agency"
            });
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException) { return Results.Conflict(new { message = "En byråförfrågan finns redan. Uppdatera sidan." }); }
            return Results.Ok(new { status = "pending_agency", message = "Förfrågan skickad. Byrån måste acceptera först." });
        });

        // Used when the firm does not exist in the directory.
        account.MapPost("/invite-email", async (InviteAgencyEmailRequest input, HttpContext ctx,
            IAntiforgery csrf, TaxoraDb db, AgencyInvitationSender sender, CancellationToken ct) =>
        {
            if (!await ValidCsrf(ctx, csrf)) return Results.BadRequest(new { message = "Uppdatera sidan och försök igen." });
            var uid = CurrentUser(ctx);
            if (uid is null) return Results.Unauthorized();
            var normalized = LoginSupport.NormalizeEmail(input.Email);
            if (normalized is null) return Results.BadRequest(new { message = "Ange en giltig e-postadress." });
            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == uid, ct);
            if (user is null) return Results.Unauthorized();
            if (normalized == user.NormalizedEmail)
                return Results.BadRequest(new { message = "Du kan inte bjuda in dig själv." });
            if (await HasCurrentLink(db, uid.Value, ct))
                return Results.Conflict(new { message = "Du har redan en byråförfrågan. Avbryt den först för att byta." });
            var orgId = await TaxiOrganizationProvisioning.EnsureSingleOrganizationAsync(db, uid.Value, ct);
            if (orgId is null)
                return Results.Conflict(new { message = "Välj vilket åkeri som ska anslutas till byrån." });
            db.AgencyClientLinks.Add(new AgencyClientLink
            {
                CustomerUserId = uid.Value, OrganizationId = orgId,
                InvitedEmailNormalized = normalized, Status = "pending_email"
            });
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException) { return Results.Conflict(new { message = "En byråförfrågan finns redan. Uppdatera sidan." }); }
            try
            {
                await sender.SendAsync(normalized, user.Email, ct);
                return Results.Ok(new { status = "pending_email", message = "Inbjudan registrerad och avisering skickad." });
            }
            catch (Exception ex)
            {
                app.Logger.LogError(ex, "Could not send accounting invitation");
                return Results.Ok(new { status = "pending_email",
                    message = "Inbjudan sparades men mejlet kunde inte skickas. Be mottagaren logga in på Taxora." });
            }
        }).RequireRateLimiting("agency-invite");

        // Cancel/withdraw instantly revokes any active accountant access.
        account.MapPost("/revoke", async (HttpContext ctx, IAntiforgery csrf, TaxoraDb db, CancellationToken ct) =>
        {
            if (!await ValidCsrf(ctx, csrf)) return Results.BadRequest(new { message = "Uppdatera sidan och försök igen." });
            var uid = CurrentUser(ctx);
            if (uid is null) return Results.Unauthorized();
            var link = await db.AgencyClientLinks.FirstOrDefaultAsync(x => x.CustomerUserId == uid &&
                (x.Status == "active" || x.Status == "pending_agency" || x.Status == "pending_email"), ct);
            if (link is null) return Results.NotFound(new { message = "Ingen aktiv byråkoppling hittades." });
            link.Status = "revoked";
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { status = "none", message = "Kopplingen är avslutad. Byrån har inte längre åtkomst." });
        });

        // Inbox contains requests directed to agency managed by user, plus email invitations
        // addressed to the user's authenticated email. No access is granted on mere receipt.
        agency.MapGet("/inbox", async (HttpContext ctx, TaxoraDb db, CancellationToken ct) =>
        {
            var uid = CurrentUser(ctx);
            if (uid is null) return Results.Unauthorized();
            var email = await db.Users.AsNoTracking().Where(x => x.Id == uid)
                .Select(x => x.NormalizedEmail).FirstOrDefaultAsync(ct);
            if (email is null) return Results.Unauthorized();
            var ids = await db.AgencyMembers.AsNoTracking().Where(x => x.UserId == uid)
                .Select(x => x.AgencyId).ToListAsync(ct);
            var pending = await db.AgencyClientLinks.AsNoTracking()
                .Where(x => (x.Status == "pending_agency" && x.AgencyId != null && ids.Contains(x.AgencyId.Value)) ||
                            (x.Status == "pending_email" && x.InvitedEmailNormalized == email))
                .OrderByDescending(x => x.CreatedAt).Take(100).ToListAsync(ct);
            var customerIds = pending.Select(l => l.CustomerUserId).Distinct().ToArray();
            var customers = await db.Users.AsNoTracking().Where(x => customerIds.Contains(x.Id))
                .Select(x => new { x.Id, x.Email }).ToDictionaryAsync(x => x.Id, ct);
            return Results.Ok(pending.Select(x => new
            {
                id = x.Id, customerEmail = customers.GetValueOrDefault(x.CustomerUserId)?.Email ?? "Okänd kund",
                status = x.Status, agencyId = x.AgencyId, createdAt = x.CreatedAt
            }));
        });

        agency.MapPost("/requests/{linkId:guid}/accept", async (Guid linkId, AcceptAgencyRequest input,
            HttpContext ctx, IAntiforgery csrf, TaxoraDb db, CancellationToken ct) =>
        {
            if (!await ValidCsrf(ctx, csrf)) return Results.BadRequest(new { message = "Uppdatera sidan och försök igen." });
            var uid = CurrentUser(ctx);
            if (uid is null) return Results.Unauthorized();
            if (!await db.AgencyMembers.AnyAsync(x => x.AgencyId == input.AgencyId && x.UserId == uid && x.Role == "owner", ct))
                return Results.Forbid();
            var email = await db.Users.AsNoTracking().Where(x => x.Id == uid)
                .Select(x => x.NormalizedEmail).FirstOrDefaultAsync(ct);
            var link = await db.AgencyClientLinks.FirstOrDefaultAsync(x => x.Id == linkId, ct);
            if (link is null) return Results.NotFound();
            var entitled = (link.Status == "pending_agency" && link.AgencyId == input.AgencyId) ||
                           (link.Status == "pending_email" && link.InvitedEmailNormalized == email);
            if (!entitled) return Results.Forbid();
            link.AgencyId = input.AgencyId;
            link.Status = "active";
            link.ActivatedAt = DateTimeOffset.UtcNow;
            // The accountant can now view this customer's report metadata through authorized APIs.
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { status = "active", message = "Kunden har anslutits till din redovisningsbyrå." });
        });

        agency.MapPost("/requests/{linkId:guid}/decline", async (Guid linkId,
            HttpContext ctx, IAntiforgery csrf, TaxoraDb db, CancellationToken ct) =>
        {
            if (!await ValidCsrf(ctx, csrf)) return Results.BadRequest(new { message = "Uppdatera sidan och försök igen." });
            var uid = CurrentUser(ctx);
            if (uid is null) return Results.Unauthorized();
            var email = await db.Users.AsNoTracking().Where(x => x.Id == uid)
                .Select(x => x.NormalizedEmail).FirstOrDefaultAsync(ct);
            var agencyIds = await db.AgencyMembers.AsNoTracking().Where(x => x.UserId == uid && x.Role == "owner")
                .Select(x => x.AgencyId).ToListAsync(ct);
            var link = await db.AgencyClientLinks.FirstOrDefaultAsync(x => x.Id == linkId, ct);
            if (link is null) return Results.NotFound();
            var entitled = (link.Status == "pending_agency" && link.AgencyId != null && agencyIds.Contains(link.AgencyId.Value)) ||
                           (link.Status == "pending_email" && link.InvitedEmailNormalized == email);
            if (!entitled) return Results.Forbid();
            link.Status = "declined";
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { status = "declined", message = "Förfrågan har avböjts." });
        });

        agency.MapGet("/clients", async (HttpContext ctx, TaxoraDb db, CancellationToken ct) =>
        {
            var uid = CurrentUser(ctx);
            if (uid is null) return Results.Unauthorized();
            var accessible = await (from l in db.AgencyClientLinks.AsNoTracking()
                                    join m in db.AgencyMembers.AsNoTracking() on l.AgencyId equals (Guid?)m.AgencyId
                                    join u in db.Users.AsNoTracking() on l.CustomerUserId equals u.Id
                                    where m.UserId == uid && l.Status == "active"
                                    orderby u.Email
                                    select new { userId = u.Id, email = u.Email, agencyId = m.AgencyId })
                .ToListAsync(ct);
            return Results.Ok(accessible);
        });

        agency.MapGet("/clients/{customerId:guid}/reports", async (Guid customerId,
            HttpContext ctx, TaxoraDb db, CancellationToken ct) =>
        {
            var uid = CurrentUser(ctx);
            if (uid is null) return Results.Unauthorized();
            var allowed = await (from l in db.AgencyClientLinks.AsNoTracking()
                                 join m in db.AgencyMembers.AsNoTracking() on l.AgencyId equals (Guid?)m.AgencyId
                                 where l.CustomerUserId == customerId && l.Status == "active" && m.UserId == uid
                                 select l.Id).AnyAsync(ct);
            if (!allowed) return Results.Forbid();
            return Results.Ok(await db.MonthlyReports.AsNoTracking()
                .Where(x => x.UserId == customerId).OrderByDescending(x => x.Period)
                .Take(24).Select(x => new { x.Id, x.Period, x.Source, x.Status, x.CreatedAt })
                .ToListAsync(ct));
        });
    }

    private static Task<bool> HasCurrentLink(TaxoraDb db, Guid uid, CancellationToken ct) =>
        db.AgencyClientLinks.AnyAsync(x => x.CustomerUserId == uid &&
            (x.Status == "pending_agency" || x.Status == "pending_email" || x.Status == "active"), ct);
}
