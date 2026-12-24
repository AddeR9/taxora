using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Auth;
using Taxora.Api.Data;
using Taxora.Api.Organizations;

namespace Taxora.Api.Agencies;

public sealed record CreateAgencyRequest(string? Name, string? OrganizationNumber);
public sealed record SelectAgencyRequest(Guid AgencyId);
public sealed record InviteAgencyEmailRequest(string? Email);
public sealed record AcceptAgencyRequest(Guid AgencyId);
public sealed record InviteCustomerRequest(string? Email);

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
            IAntiforgery csrf, TaxoraDb db, IAgencyInvitationSender sender, CancellationToken ct) =>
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
            var customerIds = pending.Where(l => l.CustomerUserId.HasValue)
                .Select(l => l.CustomerUserId!.Value).Distinct().ToArray();
            var customers = await db.Users.AsNoTracking().Where(x => customerIds.Contains(x.Id))
                .Select(x => new { x.Id, x.Email, x.FirstName, x.LastName })
                .ToDictionaryAsync(x => x.Id, ct);
            var organizationIds = pending.Where(x => x.OrganizationId.HasValue)
                .Select(x => x.OrganizationId!.Value).Distinct().ToArray();
            var organizationNames = await db.Organizations.AsNoTracking()
                .Where(x => organizationIds.Contains(x.Id))
                .Select(x => new { x.Id, x.DisplayName })
                .ToDictionaryAsync(x => x.Id, x => x.DisplayName, ct);
            return Results.Ok(pending.Select(link =>
            {
                var customer = link.CustomerUserId is Guid id
                    ? customers.GetValueOrDefault(id) : null;
                var organizationName = link.OrganizationId is Guid orgId
                    ? organizationNames.GetValueOrDefault(orgId) : null;
                return new
                {
                    id = link.Id,
                    customerEmail = customer?.Email ?? "Okänd kund",
                    companyName = organizationName == "Åkeri – komplettera företagsuppgifter"
                        ? null : organizationName,
                    contactName = string.Join(" ", new[] { customer?.FirstName, customer?.LastName }
                        .Where(part => !string.IsNullOrWhiteSpace(part)).Select(part => part!.Trim())),
                    status = link.Status, agencyId = link.AgencyId, createdAt = link.CreatedAt
                };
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


        // A firm may invite an email address even when the customer has not yet joined Taxora.
        // The invitation itself never grants access to reports. The future customer must log in
        // with the invited address and explicitly accept before an active link is created.
        agency.MapPost("/{agencyId:guid}/invite-customer", async (Guid agencyId,
            InviteCustomerRequest input, HttpContext ctx, IAntiforgery csrf, TaxoraDb db,
            IAgencyInvitationSender sender, CancellationToken ct) =>
        {
            if (!await ValidCsrf(ctx, csrf)) return Results.BadRequest(new { message = "Uppdatera sidan och försök igen." });
            var uid = CurrentUser(ctx);
            if (uid is null) return Results.Unauthorized();
            if (!await db.AgencyMembers.AnyAsync(m =>
                m.AgencyId == agencyId && m.UserId == uid && m.Role == "owner", ct))
                return Results.Forbid();
            var invitedEmail = LoginSupport.NormalizeEmail(input.Email);
            if (invitedEmail is null) return Results.BadRequest(new { message = "Ange en giltig e-postadress." });
            var ownEmail = await db.Users.AsNoTracking().Where(u => u.Id == uid)
                .Select(u => u.NormalizedEmail).FirstOrDefaultAsync(ct);
            if (ownEmail is null) return Results.Unauthorized();
            if (invitedEmail == ownEmail)
                return Results.BadRequest(new { message = "Du kan inte bjuda in dig själv." });
            var agencyName = await db.AccountingAgencies.AsNoTracking().Where(a => a.Id == agencyId)
                .Select(a => a.Name).FirstOrDefaultAsync(ct);
            if (agencyName is null) return Results.NotFound();
            if (await db.AgencyClientLinks.AnyAsync(l =>
                l.InvitedCustomerEmailNormalized == invitedEmail && l.Status == "pending_customer", ct))
                return Results.Conflict(new { message = "En kundinbjudan är redan skickad till den adressen." });

            db.AgencyClientLinks.Add(new AgencyClientLink
            {
                AgencyId = agencyId,
                InvitedCustomerEmailNormalized = invitedEmail,
                Status = "pending_customer"
                // No CustomerUserId or OrganizationId until the invited user accepts.
            });
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException) { return Results.Conflict(new { message = "En inbjudan finns redan. Uppdatera sidan." }); }
            try
            {
                await sender.SendCustomerAsync(invitedEmail, agencyName, ct);
                return Results.Ok(new { message = "Inbjudan registrerad och skickad. Kunden måste godkänna." });
            }
            catch (Exception ex)
            {
                app.Logger.LogError(ex, "Could not send customer invitation");
                return Results.Ok(new { message = "Inbjudan sparades men mejlet kunde inte skickas. Be kunden logga in med den inbjudna e-postadressen." });
            }
        }).RequireRateLimiting("agency-invite");

        agency.MapGet("/outgoing-invitations", async (HttpContext ctx, TaxoraDb db, CancellationToken ct) =>
        {
            var uid = CurrentUser(ctx);
            if (uid is null) return Results.Unauthorized();
            var agencyIds = await db.AgencyMembers.AsNoTracking()
                .Where(m => m.UserId == uid && m.Role == "owner")
                .Select(m => m.AgencyId).ToListAsync(ct);
            return Results.Ok(await db.AgencyClientLinks.AsNoTracking()
                .Where(l => l.Status == "pending_customer" && l.AgencyId.HasValue &&
                    agencyIds.Contains(l.AgencyId.Value))
                .OrderByDescending(l => l.CreatedAt).Take(100)
                .Select(l => new { l.Id, l.AgencyId, email = l.InvitedCustomerEmailNormalized, l.CreatedAt })
                .ToListAsync(ct));
        });

        agency.MapPost("/invitations/{linkId:guid}/cancel", async (Guid linkId,
            HttpContext ctx, IAntiforgery csrf, TaxoraDb db, CancellationToken ct) =>
        {
            if (!await ValidCsrf(ctx, csrf)) return Results.BadRequest(new { message = "Uppdatera sidan och försök igen." });
            var uid = CurrentUser(ctx);
            if (uid is null) return Results.Unauthorized();
            var link = await db.AgencyClientLinks
                .FirstOrDefaultAsync(l => l.Id == linkId && l.Status == "pending_customer", ct);
            if (link?.AgencyId is not Guid agencyId) return Results.NotFound();
            if (!await db.AgencyMembers.AnyAsync(m =>
                m.UserId == uid && m.AgencyId == agencyId && m.Role == "owner", ct))
                return Results.Forbid();
            link.Status = "revoked";
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { message = "Kundinbjudan har återkallats." });
        });

        account.MapGet("/invitations", async (HttpContext ctx, TaxoraDb db, CancellationToken ct) =>
        {
            var uid = CurrentUser(ctx);
            if (uid is null) return Results.Unauthorized();
            var email = await db.Users.AsNoTracking().Where(u => u.Id == uid)
                .Select(u => u.NormalizedEmail).FirstOrDefaultAsync(ct);
            if (email is null) return Results.Unauthorized();
            var invitations = await (from link in db.AgencyClientLinks.AsNoTracking()
                                     join firm in db.AccountingAgencies.AsNoTracking()
                                         on link.AgencyId equals (Guid?)firm.Id
                                     where link.Status == "pending_customer" &&
                                           link.InvitedCustomerEmailNormalized == email
                                     orderby link.CreatedAt descending
                                     select new { id = link.Id, agencyId = firm.Id,
                                         agencyName = firm.Name, firm.DirectoryStatus, link.CreatedAt })
                .Take(100).ToListAsync(ct);
            return Results.Ok(invitations);
        });

        account.MapPost("/invitations/{linkId:guid}/accept", async (Guid linkId,
            HttpContext ctx, IAntiforgery csrf, TaxoraDb db, CancellationToken ct) =>
        {
            if (!await ValidCsrf(ctx, csrf)) return Results.BadRequest(new { message = "Uppdatera sidan och försök igen." });
            var uid = CurrentUser(ctx);
            if (uid is null) return Results.Unauthorized();
            var email = await db.Users.AsNoTracking().Where(u => u.Id == uid)
                .Select(u => u.NormalizedEmail).FirstOrDefaultAsync(ct);
            if (email is null) return Results.Unauthorized();
            var link = await db.AgencyClientLinks
                .FirstOrDefaultAsync(l => l.Id == linkId && l.Status == "pending_customer", ct);
            if (link is null) return Results.NotFound();
            if (link.InvitedCustomerEmailNormalized != email) return Results.Forbid();
            if (await HasCurrentLink(db, uid.Value, ct))
                return Results.Conflict(new { message = "Du har redan en byråkoppling eller förfrågan. Avsluta den först." });
            var orgId = await TaxiOrganizationProvisioning.EnsureSingleOrganizationAsync(db, uid.Value, ct);
            if (orgId is null)
                return Results.Conflict(new { message = "Välj vilket åkeri som ska anslutas till byrån." });
            // An invited member may share only an organisation they administer.
            if (!await db.OrganizationMembers.AnyAsync(m =>
                m.UserId == uid.Value && m.OrganizationId == orgId.Value &&
                (m.Role == "owner" || m.Role == "admin"), ct))
                return Results.Forbid();
            link.CustomerUserId = uid.Value;
            link.OrganizationId = orgId.Value;
            link.Status = "active";
            link.ActivatedAt = DateTimeOffset.UtcNow;
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException) { return Results.Conflict(new { message = "En annan byråkoppling finns redan. Uppdatera sidan." }); }
            return Results.Ok(new { message = "Redovisningsbyrån är nu ansluten till ditt åkeri." });
        });

        account.MapPost("/invitations/{linkId:guid}/decline", async (Guid linkId,
            HttpContext ctx, IAntiforgery csrf, TaxoraDb db, CancellationToken ct) =>
        {
            if (!await ValidCsrf(ctx, csrf)) return Results.BadRequest(new { message = "Uppdatera sidan och försök igen." });
            var uid = CurrentUser(ctx);
            if (uid is null) return Results.Unauthorized();
            var email = await db.Users.AsNoTracking().Where(u => u.Id == uid)
                .Select(u => u.NormalizedEmail).FirstOrDefaultAsync(ct);
            var link = await db.AgencyClientLinks
                .FirstOrDefaultAsync(l => l.Id == linkId && l.Status == "pending_customer", ct);
            if (link is null) return Results.NotFound();
            if (email is null || link.InvitedCustomerEmailNormalized != email) return Results.Forbid();
            link.Status = "declined";
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { message = "Byråns inbjudan har avböjts." });
        });

        agency.MapGet("/clients", async (HttpContext ctx, TaxoraDb db, CancellationToken ct) =>
        {
            var uid = CurrentUser(ctx);
            if (uid is null) return Results.Unauthorized();
            var accessible = await (from l in db.AgencyClientLinks.AsNoTracking()
                                    join m in db.AgencyMembers.AsNoTracking() on l.AgencyId equals (Guid?)m.AgencyId
                                    join u in db.Users.AsNoTracking() on l.CustomerUserId equals (Guid?)u.Id
                                    where m.UserId == uid && l.Status == "active" && l.OrganizationId != null
                                    orderby u.Email
                                    select new { userId = u.Id, email = u.Email, u.FirstName, u.LastName,
                                        agencyId = m.AgencyId, organizationId = l.OrganizationId })
                .ToListAsync(ct);
            var orgIds = accessible.Where(c => c.organizationId.HasValue)
                .Select(c => c.organizationId!.Value).Distinct().ToArray();
            var orgNames = await db.Organizations.AsNoTracking()
                .Where(o => orgIds.Contains(o.Id))
                .Select(o => new { o.Id, o.DisplayName })
                .ToDictionaryAsync(o => o.Id, o => o.DisplayName, ct);
            return Results.Ok(accessible.Select(c => new
            {
                c.userId, c.email, c.agencyId, c.organizationId,
                contactName = string.Join(" ", new[] { c.FirstName, c.LastName }
                    .Where(part => !string.IsNullOrWhiteSpace(part)).Select(part => part!.Trim())),
                organizationName = c.organizationId is Guid orgId &&
                    orgNames.TryGetValue(orgId, out var name) &&
                    name != "Åkeri – komplettera företagsuppgifter" ? name : c.email
            }));
        });

        // One bounded-period overview for all organizations the signed-in accountant can access.
        // A stored source is evidence of receipt, not a live verification of the file or completed bookkeeping.
        agency.MapGet("/clients/monthly-overview", async (string? month, HttpContext ctx, TaxoraDb db, CancellationToken ct) =>
        {
            var uid = CurrentUser(ctx);
            if (uid is null) return Results.Unauthorized();
            if (!DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var period) || period.Year < 2000)
                return Results.BadRequest(new { message = "Ange en giltig månad (ÅÅÅÅ-MM)." });
            var authorized = db.AgencyClientLinks.AsNoTracking()
                .Where(l => l.Status == "active" && l.OrganizationId != null && l.CustomerUserId != null &&
                    db.AgencyMembers.Any(m => m.UserId == uid && m.AgencyId == l.AgencyId))
                .Select(l => l.OrganizationId!.Value).Distinct();
            var counts = await db.AccountingDocuments.AsNoTracking()
                .Where(d => authorized.Contains(d.OrganizationId) && d.Period == period && d.ExcludedAt == null)
                .GroupBy(d => d.OrganizationId)
                .Select(g => new { OrganizationId = g.Key, Total = g.Count(),
                    Reviewed = g.Count(d => d.Status == "reviewed"),
                    Posted = g.Count(d => d.Status == "reviewed" && d.PostingJson != null),
                    Analyzing = g.Count(d => d.AnalysisState == "queued" || d.AnalysisState == "processing"),
                    ToReview = g.Count(d => d.Status == "needs_review" && d.AnalysisState != "queued" &&
                        d.AnalysisState != "processing" && d.AnalysisState != "manual_akarnet") })
                .ToDictionaryAsync(x => x.OrganizationId, ct);
            var reportRows = await db.MonthlyReports.AsNoTracking()
                .Where(r => r.OrganizationId != null && authorized.Contains(r.OrganizationId.Value) && r.Period == period)
                .Select(r => new { OrganizationId = r.OrganizationId!.Value, r.Status,
                    HasSource = db.SourceDocuments.Any(d => d.MonthlyReportId == r.Id &&
                        d.OrganizationId == r.OrganizationId &&
                        (d.ValidationStatus == "pending_review" || d.ValidationStatus == "verified_empty")) })
                .ToListAsync(ct);
            var reports = reportRows.ToLookup(r => r.OrganizationId);
            // Re-evaluate access before returning; revoked or pending links never produce a row.
            var organizations = await authorized.ToListAsync(ct);
            ctx.Response.Headers.CacheControl = "no-store, private";
            return Results.Ok(organizations.Select(org =>
            {
                var c = counts.GetValueOrDefault(org);
                var rows = reports[org].ToArray();
                var received = rows.Count(r => r.HasSource);
                var reportState = rows.Length == 0 ? "missing" :
                    received == rows.Length ? "received" :
                    rows.Any(r => !r.HasSource && (r.Status == "failed" || r.Status == "error")) ? "failed" : "pending";
                return new { organizationId = org, reportState, reportCount = rows.Length, receivedCount = received,
                    total = c?.Total ?? 0, reviewed = c?.Reviewed ?? 0, posted = c?.Posted ?? 0,
                    analyzing = c?.Analyzing ?? 0, toReview = c?.ToReview ?? 0 };
            }));
        });

        // Only work that the caller may actually review is included. Never fetch originals in the queue.
        agency.MapGet("/review-queue", async (string? month, string? kind, string? search, int? page,
            HttpContext ctx, TaxoraDb db, IConfiguration config, CancellationToken ct) =>
        {
            var uid = CurrentUser(ctx);
            if (uid is null) return Results.Unauthorized();
            if (page is < 0 or > 10000 || search?.Length > 160 ||
                kind is not (null or "all" or "receipt" or "invoice" or "other" or "report"))
                return Results.BadRequest();
            DateOnly? period = null;
            if (month is not (null or "all" or "unassigned"))
            {
                if (!DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var parsed) || parsed.Year < 2000)
                    return Results.BadRequest();
                period = parsed;
            }
            var scope = db.AgencyClientLinks.AsNoTracking()
                .Where(l => l.Status == "active" && l.OrganizationId != null && l.CustomerUserId != null &&
                    db.AgencyMembers.Any(m => m.UserId == uid && m.AgencyId == l.AgencyId &&
                        (m.Role == "owner" || m.Role == "admin")));
            var customers = from l in scope
                            join org in db.Organizations.AsNoTracking() on l.OrganizationId equals (Guid?)org.Id
                            join u in db.Users.AsNoTracking() on l.CustomerUserId equals (Guid?)u.Id
                            select new { OrganizationId = org.Id, CustomerId = u.Id, Name = org.DisplayName, u.Email };
            var docs = from d in db.AccountingDocuments.AsNoTracking()
                       join c in customers on d.OrganizationId equals c.OrganizationId
                       where d.ExcludedAt == null && d.Status == "needs_review" &&
                           d.AnalysisState != "queued" && d.AnalysisState != "processing" && d.AnalysisState != "manual_akarnet"
                       select new { d, c };
            var reports = from r in db.MonthlyReports.AsNoTracking()
                          join c in customers on r.OrganizationId equals (Guid?)c.OrganizationId
                          where r.Source == "akarnet" && r.SalesPostingJson == null &&
                            db.SourceDocuments.Where(d => d.OrganizationId == r.OrganizationId &&
                                d.MonthlyReportId == r.Id &&
                                (d.ValidationStatus == "pending_review" || d.ValidationStatus == "verified_empty"))
                                .OrderByDescending(d => d.CreatedAt).ThenByDescending(d => d.Id)
                                .Select(d => d.ValidationStatus).FirstOrDefault() == "pending_review"
                          select new { r, c };
            if (month == "unassigned")
            {
                docs = docs.Where(x => x.d.Period == null);
                reports = reports.Where(x => false);
            }
            else if (period.HasValue)
            {
                docs = docs.Where(x => x.d.Period == period);
                reports = reports.Where(x => x.r.Period == period.Value);
            }
            var needle = search?.Trim().ToLowerInvariant();
            if (!string.IsNullOrEmpty(needle))
            {
                docs = docs.Where(x => x.c.Name.ToLower().Contains(needle) || x.c.Email.ToLower().Contains(needle) ||
                    x.d.FileName.ToLower().Contains(needle) || (x.d.Supplier != null && x.d.Supplier.ToLower().Contains(needle)));
                reports = reports.Where(x => x.c.Name.ToLower().Contains(needle) || x.c.Email.ToLower().Contains(needle) ||
                    x.r.Source.ToLower().Contains(needle));
            }
            var counts = await docs.GroupBy(x => x.d.Kind).Select(g => new { Kind = g.Key, Count = g.Count() }).ToListAsync(ct);
            var reportCount = await reports.CountAsync(ct);
            var receipt = counts.Where(x => x.Kind == "receipt").Sum(x => x.Count);
            var invoice = counts.Where(x => x.Kind == "invoice").Sum(x => x.Count);
            var other = counts.Where(x => x.Kind != "receipt" && x.Kind != "invoice").Sum(x => x.Count);
            var summary = new { receipt, invoice, other, report = reportCount, documents = receipt + invoice + other };
            var offset = (page ?? 0) * 25;
            ctx.Response.Headers.CacheControl = "no-store, private";
            if (kind == "report")
            {
                var rows = await reports.OrderBy(x => x.r.CreatedAt).ThenBy(x => x.r.Id).Skip(offset).Take(25)
                    .Select(x => new { id = x.r.Id, organizationId = x.c.OrganizationId, customerId = x.c.CustomerId,
                        customerName = x.c.Name, kind = "report", period = (DateOnly?)x.r.Period,
                        fileName = x.r.Source, supplier = (string?)null, grossAmount = (decimal?)null,
                        currency = (string?)null, createdAt = x.r.CreatedAt })
                    .ToListAsync(ct);
                return Results.Ok(new { summary, total = reportCount, rows });
            }
            if (kind == "other") docs = docs.Where(x => x.d.Kind != "receipt" && x.d.Kind != "invoice");
            else if (kind is "receipt" or "invoice") docs = docs.Where(x => x.d.Kind == kind);
            var total = kind == "receipt" ? receipt : kind == "invoice" ? invoice : kind == "other" ? other : summary.documents;
            var documentRows = await docs.OrderBy(x => x.d.CreatedAt).ThenBy(x => x.d.Id).Skip(offset).Take(25)
                .Select(x => new { id = x.d.Id, organizationId = x.c.OrganizationId, customerId = x.c.CustomerId,
                    customerName = x.c.Name, kind = x.d.Kind, period = x.d.Period, fileName = x.d.FileName,
                    supplier = x.d.Supplier, grossAmount = x.d.GrossAmount, currency = x.d.Currency, createdAt = x.d.CreatedAt })
                .ToListAsync(ct);
            var placed = config.GetValue<bool>(LearnedPlacementStore.Flag)
                ? await LearnedPlacementStore.OpenLabels(db, documentRows.Select(r => r.id).ToArray(), ct) : new();
            return Results.Ok(new { summary, total, rows = documentRows.Select(r => new { r.id, r.organizationId, r.customerId,
                r.customerName, r.kind, r.period, r.fileName, r.supplier, r.grossAmount, r.currency, r.createdAt,
                placement = placed.GetValueOrDefault(r.id) }) });
        });

        agency.MapGet("/clients/{customerId:guid}/reports", async (Guid customerId,
            HttpContext ctx, TaxoraDb db, CancellationToken ct) =>
        {
            var uid = CurrentUser(ctx);
            if (uid is null) return Results.Unauthorized();
            // Authorize against the active agency + taxi organisation link, never email alone.
            var organizationId = await (from l in db.AgencyClientLinks.AsNoTracking()
                                        join m in db.AgencyMembers.AsNoTracking()
                                            on l.AgencyId equals (Guid?)m.AgencyId
                                        where l.CustomerUserId == customerId &&
                                              l.OrganizationId != null &&
                                              l.Status == "active" && m.UserId == uid
                                        select l.OrganizationId).FirstOrDefaultAsync(ct);
            if (organizationId is null) return Results.Forbid();
            return Results.Ok(await db.MonthlyReports.AsNoTracking()
                .Where(x => x.OrganizationId == organizationId).OrderByDescending(x => x.Period)
                .Take(24).Select(x => new { x.Id, x.Period, x.Source, x.Status, x.CreatedAt })
                .ToListAsync(ct));
        });
    }

    private static Task<bool> HasCurrentLink(TaxoraDb db, Guid uid, CancellationToken ct) =>
        db.AgencyClientLinks.AnyAsync(x => x.CustomerUserId == uid &&
            (x.Status == "pending_agency" || x.Status == "pending_email" || x.Status == "active"), ct);
}
