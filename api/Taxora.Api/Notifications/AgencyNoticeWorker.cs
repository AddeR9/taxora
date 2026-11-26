using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;
using WebPush;

namespace Taxora.Api.Notifications;

/// <summary>Derives durable notices from committed source rows, including imports and cloud worker reports.
/// Each event is unique per recipient and customer link. Reconciliation is restart-safe.</summary>
public sealed class AgencyNoticeWorker(IServiceScopeFactory scopes, IConfiguration config, ILogger<AgencyNoticeWorker> logger) : BackgroundService
{
    internal static async Task ReconcileAsync(TaxoraDb db, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var cutoff = now.AddDays(-90);
        await db.AgencyNotices.Where(n => n.CreatedAt < cutoff).ExecuteDeleteAsync(ct);
        // Notification events are metadata only; never copy originals, amounts or supplier names.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "AgencyNotices" ("Id","UserId","LinkId","SourceId","Kind","GroupKey","Period","CreatedAt","ObservedAt")
            SELECT gen_random_uuid(), m."UserId", l."Id", d."Id", 'documents',
                l."Id"::text || ':documents:' || extract(epoch FROM date_bin(interval '15 minutes',d."CreatedAt",timestamptz '2000-01-01'))::bigint::text,
                NULL, d."CreatedAt", {now}
            FROM "AccountingDocuments" d
            JOIN "AgencyClientLinks" l ON l."OrganizationId"=d."OrganizationId" AND l."Status"='active'
            JOIN "AgencyMembers" m ON m."AgencyId"=l."AgencyId"
            WHERE d."CreatedAt">={cutoff} AND d."CreatedAt">=coalesce(l."ActivatedAt",l."CreatedAt")
              AND d."CreatedAt">=m."CreatedAt" AND d."ExcludedAt" IS NULL AND d."AnalysisState"<>'manual_akarnet'
            ON CONFLICT ("UserId","LinkId","Kind","SourceId") DO NOTHING
            """, ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "AgencyNotices" ("Id","UserId","LinkId","SourceId","Kind","GroupKey","Period","CreatedAt","ObservedAt")
            SELECT gen_random_uuid(), m."UserId", l."Id", d."Id", 'report',
                l."Id"::text || ':report:' || d."Id"::text, r."Period", d."CreatedAt", {now}
            FROM "SourceDocuments" d
            JOIN "MonthlyReports" r ON r."Id"=d."MonthlyReportId" AND r."OrganizationId"=d."OrganizationId"
            JOIN "AgencyClientLinks" l ON l."OrganizationId"=d."OrganizationId" AND l."Status"='active'
            JOIN "AgencyMembers" m ON m."AgencyId"=l."AgencyId"
            WHERE d."CreatedAt">={cutoff} AND d."CreatedAt">=coalesce(l."ActivatedAt",l."CreatedAt")
              AND d."CreatedAt">=m."CreatedAt" AND d."ValidationStatus" IN ('pending_review','verified_empty')
            ON CONFLICT ("UserId","LinkId","Kind","SourceId") DO NOTHING
            """, ct);
        // Both directed requests and email-addressed requests, including answered requests in history.
        // Outgoing invitations are a distinct flow and never masquerade as incoming requests.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "AgencyNotices" ("Id","UserId","LinkId","SourceId","Kind","GroupKey","Period","CreatedAt","ObservedAt")
            SELECT gen_random_uuid(), recipient."UserId", l."Id", l."Id", 'request',
                l."Id"::text || ':request', NULL, l."CreatedAt", {now}
            FROM "AgencyClientLinks" l
            CROSS JOIN LATERAL (
                SELECT m."UserId" FROM "AgencyMembers" m WHERE m."AgencyId"=l."AgencyId" AND m."CreatedAt"<=l."CreatedAt"
                UNION
                SELECT u."Id" AS "UserId" FROM "Users" u WHERE u."NormalizedEmail"=l."InvitedEmailNormalized"
            ) recipient
            WHERE l."CreatedAt">={cutoff} AND l."OrganizationId" IS NOT NULL AND l."CustomerUserId" IS NOT NULL
              AND l."InvitedCustomerEmailNormalized" IS NULL
              AND l."Status" IN ('pending_agency','pending_email','active','declined')
            ON CONFLICT ("UserId","LinkId","Kind","SourceId") DO NOTHING
            """, ct);
        // A reminder followed by a received report is already represented by the report event.
        // No "requested receipt" event is fabricated without a real request relation.
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Wait for application startup (local migration / deployment health).
        await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(60));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<TaxoraDb>();
                await ReconcileAsync(db, stoppingToken);
                if (PushEndpoints.Enabled(config)) await SendPendingAsync(db, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogWarning("Agency notification reconciliation failed ({ErrorType}).", ex.GetType().Name); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task SendPendingAsync(TaxoraDb db, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        // Never send a backlog of historical pushes after deployment or downtime.
        var recent = now.AddMinutes(-30);
        await db.AgencyNotices.Where(n => n.PushHandledAt == null && (n.CreatedAt < recent || n.ReadAt != null))
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.PushHandledAt, (DateTimeOffset?)now), ct);
        var settled = now.AddMinutes(-1);
        var documentsSettled = now.AddMinutes(-15);
        var groups = await db.AgencyNotices.AsNoTracking()
            .Where(n => n.PushHandledAt == null && n.ObservedAt <= settled && n.CreatedAt >= recent)
            .GroupBy(n => new { n.UserId, n.GroupKey, n.Kind })
            .Where(g => g.Key.Kind != "documents" || g.Max(n => n.CreatedAt) <= documentsSettled)
            .OrderBy(g => g.Min(n => n.CreatedAt)).Take(100).Select(g => g.Key).ToListAsync(ct);
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(10) };
        using var client = new WebPushClient(http);
        var vapid = new VapidDetails(config["Push:Subject"], config["Push:PublicKey"], config["Push:PrivateKey"]);
        foreach (var group in groups)
        {
            ct.ThrowIfCancellationRequested();
            // The group is claimed before any external I/O. Multiple API replicas cannot duplicate a push.
            var groupRows = db.AgencyNotices.Where(n => n.UserId == group.UserId && n.GroupKey == group.GroupKey);
            var prior = await groupRows.AnyAsync(n => n.PushHandledAt != null, ct);
            var claimed = await groupRows.Where(n => n.PushHandledAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(n => n.PushHandledAt, (DateTimeOffset?)now), ct);
            if (prior || claimed == 0) continue;
            var prefs = await db.AgencyNoticePreferences.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == group.UserId, ct);
            // Require explicit saved preferences in addition to browser permission/subscription.
            if (prefs == null || !(group.Kind switch { "request" => prefs.Requests, "report" => prefs.Reports, "documents" => prefs.Documents, _ => false })) continue;
            if (!await AgencyNoticeEndpoints.Visible(db, group.UserId).AnyAsync(n => n.GroupKey == group.GroupKey && n.ReadAt == null, ct)) continue;
            var devices = await db.DevicePushSubscriptions.AsNoTracking().Where(d => d.UserId == group.UserId).Take(10).ToListAsync(ct);
            // Lock-screen text intentionally omits names, amounts, periods and filenames.
            var payload = JsonSerializer.Serialize(new { type = "agency_notice", kind = group.Kind, groupKey = group.GroupKey });
            foreach (var d in devices)
            {
                if (!PushEndpoints.ValidEndpoint(d.Endpoint)) continue;
                if (!await AgencyNoticeEndpoints.Visible(db, group.UserId).AnyAsync(n => n.GroupKey == group.GroupKey && n.ReadAt == null, ct)) break;
                try { await client.SendNotificationAsync(new PushSubscription(d.Endpoint, d.P256dh, d.Auth), payload, vapid, ct); }
                catch (WebPushException ex) when (ex.StatusCode is HttpStatusCode.Gone or HttpStatusCode.NotFound)
                { await db.DevicePushSubscriptions.Where(x => x.Id == d.Id && x.UserId == group.UserId).ExecuteDeleteAsync(ct); }
                catch (Exception) when (!ct.IsCancellationRequested) { logger.LogWarning("Agency push transport rejected a notification."); }
            }
        }
    }
}
