using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;

namespace Taxora.Api.Notifications;

public sealed record AgencyNoticeRead(string? GroupKey, DateTimeOffset Through);
public sealed record AgencyPushPreferences(bool Requests, bool Reports, bool Documents);

public static class AgencyNoticeEndpoints
{
    private static Guid? UserId(HttpContext ctx) =>
        Guid.TryParse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    // Current authorization, not a historical snapshot, governs every read and push.
    internal static IQueryable<AgencyNotice> Visible(TaxoraDb db, Guid uid)
    {
        var cutoff = DateTimeOffset.UtcNow.AddDays(-90);
        return db.AgencyNotices.Where(n => n.UserId == uid && n.CreatedAt >= cutoff &&
            db.AgencyClientLinks.Any(l => l.Id == n.LinkId &&
                ((n.Kind == "request" && l.Status != "revoked" &&
                    ((l.InvitedEmailNormalized != null && db.Users.Any(u => u.Id == uid && u.NormalizedEmail == l.InvitedEmailNormalized)) ||
                     (l.AgencyId != null && db.AgencyMembers.Any(m => m.UserId == uid && m.AgencyId == l.AgencyId)))) ||
                 (n.Kind != "request" && l.Status == "active" &&
                    db.AgencyMembers.Any(m => m.UserId == uid && m.AgencyId == l.AgencyId)))));
    }

    private static Task<bool> IsMember(TaxoraDb db, Guid uid, CancellationToken ct) =>
        db.AgencyMembers.AnyAsync(m => m.UserId == uid, ct);

    public static void MapAgencyNoticeEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/agencies/notifications").RequireAuthorization();
        api.MapGet("", async (bool? unread, int? page, HttpContext ctx, TaxoraDb db, CancellationToken ct) =>
        {
            if (UserId(ctx) is not Guid uid) return Results.Unauthorized();
            if (page is < 0 or > 10000) return Results.BadRequest();
            var through = DateTimeOffset.UtcNow;
            var visible = Visible(db, uid).AsNoTracking().Where(n => n.ObservedAt <= through);
            var groups = visible.GroupBy(n => new { n.GroupKey, n.LinkId, n.Kind, n.Period })
                .Select(g => new { g.Key.GroupKey, g.Key.LinkId, g.Key.Kind, g.Key.Period,
                    Count = g.Count(), UnreadCount = g.Count(n => n.ReadAt == null), CreatedAt = g.Max(n => n.CreatedAt) });
            var unreadCount = await groups.CountAsync(g => g.UnreadCount > 0, ct);
            if (unread == true) groups = groups.Where(g => g.UnreadCount > 0);
            var total = await groups.CountAsync(ct);
            var rows = await groups.OrderByDescending(g => g.CreatedAt).ThenBy(g => g.GroupKey)
                .Skip((page ?? 0) * 25).Take(25).ToListAsync(ct);
            var linkIds = rows.Select(r => r.LinkId).Distinct().ToArray();
            var links = await (from l in db.AgencyClientLinks.AsNoTracking()
                               where linkIds.Contains(l.Id) && l.Status != "revoked" &&
                                   Visible(db, uid).Any(n => n.LinkId == l.Id)
                               join o in db.Organizations.AsNoTracking() on l.OrganizationId equals (Guid?)o.Id
                               select new { l.Id, l.Status, l.OrganizationId, l.CustomerUserId, Name = o.DisplayName })
                .ToDictionaryAsync(l => l.Id, ct);
            ctx.Response.Headers.CacheControl = "no-store, private";
            return Results.Ok(new { through, unreadCount, total, rows = rows.Where(r => links.ContainsKey(r.LinkId))
                .Select(r => new { r.GroupKey, r.Kind, r.Period, r.Count, r.UnreadCount, r.CreatedAt,
                    CustomerName = links[r.LinkId].Name, links[r.LinkId].OrganizationId,
                    CustomerId = links[r.LinkId].CustomerUserId, LinkStatus = links[r.LinkId].Status }) });
        });
        api.MapPost("/read", async (AgencyNoticeRead input, HttpContext ctx, TaxoraDb db, IAntiforgery csrf, CancellationToken ct) =>
        {
            if (UserId(ctx) is not Guid uid) return Results.Unauthorized();
            if (!await csrf.IsRequestValidAsync(ctx) || input.Through == default ||
                input.Through > DateTimeOffset.UtcNow || input.GroupKey?.Length > 128) return Results.BadRequest();
            var query = Visible(db, uid).Where(n => n.ReadAt == null && n.ObservedAt <= input.Through);
            if (input.GroupKey != null) query = query.Where(n => n.GroupKey == input.GroupKey);
            var now = DateTimeOffset.UtcNow;
            var count = await query.ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, (DateTimeOffset?)now), ct);
            return Results.Ok(new { count });
        });
        api.MapGet("/preferences", async (HttpContext ctx, TaxoraDb db, CancellationToken ct) =>
        {
            if (UserId(ctx) is not Guid uid) return Results.Unauthorized();
            if (!await IsMember(db, uid, ct)) return Results.StatusCode(403);
            var p = await db.AgencyNoticePreferences.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == uid, ct);
            ctx.Response.Headers.CacheControl = "no-store, private";
            return Results.Ok(new AgencyPushPreferences(p?.Requests ?? true, p?.Reports ?? true, p?.Documents ?? false));
        });
        api.MapPost("/preferences", async (AgencyPushPreferences input, HttpContext ctx, TaxoraDb db, IAntiforgery csrf, CancellationToken ct) =>
        {
            if (UserId(ctx) is not Guid uid) return Results.Unauthorized();
            if (!await csrf.IsRequestValidAsync(ctx)) return Results.BadRequest();
            if (!await IsMember(db, uid, ct)) return Results.StatusCode(403);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "AgencyNoticePreferences" ("UserId","Requests","Reports","Documents")
                VALUES ({uid},{input.Requests},{input.Reports},{input.Documents})
                ON CONFLICT ("UserId") DO UPDATE SET "Requests"=EXCLUDED."Requests","Reports"=EXCLUDED."Reports","Documents"=EXCLUDED."Documents"
                """, ct);
            return Results.Ok(input);
        });
    }
}
