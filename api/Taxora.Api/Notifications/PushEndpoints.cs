using System.Net;
using System.Globalization;
using System.Text.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;
using WebPush;

namespace Taxora.Api.Notifications;

public sealed record PushKeys(string? P256dh, string? Auth);
public sealed record PushInput(string? Endpoint, PushKeys? Keys);
public sealed record PushEndpointInput(string? Endpoint);
public sealed record MonthlyReminderInput(Guid OrganizationId, string? Month);

public static class PushEndpoints
{
    private static Guid? UserId(HttpContext ctx) =>
        Guid.TryParse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
    private static string Hash(string endpoint) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(endpoint)));
    internal static bool ValidEndpoint(string? endpoint)
    {
        if (endpoint is null || endpoint.Length > 2048 ||
            !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ||
            uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
            uri.Fragment.Length != 0) return false;
        // Never allow arbitrary outbound URLs supplied by clients.
        var host = uri.IdnHost.ToLowerInvariant();
        return host == "fcm.googleapis.com" || host == "updates.push.services.mozilla.com" ||
            host == "web.push.apple.com" || host.EndsWith(".push.apple.com", StringComparison.Ordinal) ||
            host == "wns.windows.com" || host.EndsWith(".notify.windows.com", StringComparison.Ordinal) ||
            host == "push.samsungosp.com" || host.EndsWith(".push.samsungosp.com", StringComparison.Ordinal);
    }
    internal static bool Enabled(IConfiguration config) =>
        config.GetValue<bool>("Push:Enabled") &&
        !string.IsNullOrWhiteSpace(config["Push:PublicKey"]) &&
        !string.IsNullOrWhiteSpace(config["Push:PrivateKey"]) &&
        !string.IsNullOrWhiteSpace(config["Push:Subject"]);
    private static bool ValidKey(string? key, int length)
    {
        if (key is null || key.Length > 128 ||
            key.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_')) return false;
        try
        {
            var b = key.Replace('-', '+').Replace('_', '/');
            return Convert.FromBase64String(b.PadRight((b.Length + 3) / 4 * 4, '=')).Length == length;
        }
        catch (FormatException) { return false; }
    }

    public static void MapPushEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/account/push").RequireAuthorization();
        group.MapGet("/config", (HttpContext ctx, IConfiguration config) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new { enabled = Enabled(config), publicKey = Enabled(config) ? config["Push:PublicKey"] : "" });
        });
        group.MapPost("/status", async (PushEndpointInput input, HttpContext ctx, IAntiforgery csrf, TaxoraDb db, CancellationToken ct) =>
        {
            if (!await csrf.IsRequestValidAsync(ctx) || UserId(ctx) is not Guid uid || !ValidEndpoint(input.Endpoint))
                return Results.BadRequest();
            var hash = Hash(input.Endpoint!);
            return Results.Ok(new { subscribed = await db.DevicePushSubscriptions.AnyAsync(x => x.UserId == uid && x.EndpointHash == hash, ct) });
        });
        group.MapPost("/subscribe", async (PushInput input, HttpContext ctx, IAntiforgery csrf, TaxoraDb db, IConfiguration config, CancellationToken ct) =>
        {
            if (!await csrf.IsRequestValidAsync(ctx) || UserId(ctx) is not Guid uid) return Results.BadRequest();
            if (!Enabled(config)) return Results.StatusCode(503);
            if (!ValidEndpoint(input.Endpoint) || !ValidKey(input.Keys?.P256dh, 65) || !ValidKey(input.Keys?.Auth, 16))
                return Results.BadRequest(new { message = "Notisprenumerationen stöds inte." });
            var hash = Hash(input.Endpoint!);
            var existing = await db.DevicePushSubscriptions.SingleOrDefaultAsync(x => x.EndpointHash == hash, ct);
            if (existing is not null && existing.UserId != uid) return Results.Conflict(new { message = "Skapa en ny prenumeration på den här enheten." });
            if (existing is null)
            {
                if (await db.DevicePushSubscriptions.CountAsync(x => x.UserId == uid, ct) >= 10)
                    return Results.BadRequest(new { message = "För många anslutna enheter." });
                existing = new DevicePushSubscription { UserId = uid, EndpointHash = hash };
                db.DevicePushSubscriptions.Add(existing);
            }
            existing.Endpoint = input.Endpoint!;
            existing.P256dh = input.Keys!.P256dh!;
            existing.Auth = input.Keys.Auth!;
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { message = "Notiser aktiverade." });
        });
        group.MapPost("/unsubscribe", async (PushEndpointInput input, HttpContext ctx, IAntiforgery csrf, TaxoraDb db, CancellationToken ct) =>
        {
            if (!await csrf.IsRequestValidAsync(ctx) || UserId(ctx) is not Guid uid || !ValidEndpoint(input.Endpoint))
                return Results.BadRequest();
            var hash = Hash(input.Endpoint!);
            await db.DevicePushSubscriptions.Where(x => x.UserId == uid && x.EndpointHash == hash).ExecuteDeleteAsync(ct);
            return Results.Ok(new { message = "Notiser avstängda." });
        });

        app.MapPost("/api/agencies/clients/{customerId:guid}/remind", async (Guid customerId, MonthlyReminderInput input, HttpContext ctx,
            IAntiforgery csrf, TaxoraDb db, IConfiguration config, CancellationToken ct) =>
        {
            if (!await csrf.IsRequestValidAsync(ctx) || UserId(ctx) is not Guid uid) return Results.BadRequest();
            if (!Enabled(config)) return Results.Json(new { message = "Pushnotiser är ännu inte aktiverade." }, statusCode: 503);
            if (!DateOnly.TryParseExact(input.Month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var period) || input.OrganizationId == Guid.Empty)
                return Results.BadRequest(new { message = "Välj en giltig bokföringsmånad." });
            // Serialize reminders to avoid concurrent clicks bypassing the cooldown.
            await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            var agencyId = await (from link in db.AgencyClientLinks
                join member in db.AgencyMembers on link.AgencyId equals (Guid?)member.AgencyId
                where link.CustomerUserId == customerId && link.Status == "active" &&
                    link.OrganizationId == input.OrganizationId && member.UserId == uid
                select (Guid?)member.AgencyId).FirstOrDefaultAsync(ct);
            if (agencyId is null) return Results.Forbid();
            if (await db.MonthlyReports.AnyAsync(r => r.OrganizationId == input.OrganizationId && r.Period == period, ct))
                return Results.Conflict(new { message = "Månadsrapporten finns redan. Uppdatera perioden." });
            if (!await db.AccountingDocuments.AnyAsync(d => d.OrganizationId == input.OrganizationId && d.Period == period && d.ExcludedAt == null, ct))
                return Results.NotFound(new { message = "Bokföringsperioden finns inte." });
            var agencyName = await db.AccountingAgencies.Where(a => a.Id == agencyId).Select(a => a.Name).SingleAsync(ct);
            var monthLabel = period.ToString("MMMM yyyy", CultureInfo.GetCultureInfo("sv-SE"));
            var payload = JsonSerializer.Serialize(new { agencyName, monthLabel, month = period.ToString("yyyy-MM", CultureInfo.InvariantCulture) });
            // Short cooldown is opt-in and only permitted behind the staging preview gate.
            var stagingTest = config.GetValue<bool>("Push:StagingTestCooldown") &&
                !string.IsNullOrWhiteSpace(config["Staging:PreviewPassword"]);
            var cooldown = stagingTest ? TimeSpan.FromSeconds(10) : TimeSpan.FromHours(24);
            var cutoff = DateTimeOffset.UtcNow - cooldown;
            if (await db.AgencyReminders.AnyAsync(x => x.AgencyId == agencyId && x.CustomerUserId == customerId && x.OrganizationId == input.OrganizationId && x.Period == period && x.CreatedAt > cutoff, ct))
                return Results.Conflict(new { message = stagingTest ? "En påminnelse har redan skickats. Försök igen efter 10 sekunder." : "En påminnelse har redan skickats det senaste dygnet." });
            var devices = await db.DevicePushSubscriptions.AsNoTracking().Where(x => x.UserId == customerId).Take(10).ToListAsync(ct);
            if (devices.Count == 0) return Results.Conflict(new { message = "Kunden har inte aktiverat notiser." });
            var reminder = new AgencyReminder { AgencyId = agencyId.Value, CustomerUserId = customerId, SenderUserId = uid, OrganizationId = input.OrganizationId, Period = period };
            db.AgencyReminders.Add(reminder);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            var vapid = new VapidDetails(config["Push:Subject"], config["Push:PublicKey"], config["Push:PrivateKey"]);
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(10) };
            using var client = new WebPushClient(http);
            var accepted = 0;
            foreach (var device in devices)
            {
                if (!ValidEndpoint(device.Endpoint)) continue;
                try
                {
                    await client.SendNotificationAsync(new PushSubscription(device.Endpoint, device.P256dh, device.Auth), payload, vapid, ct);
                    accepted++;
                }
                catch (WebPushException ex) when (ex.StatusCode is HttpStatusCode.Gone or HttpStatusCode.NotFound)
                {
                    await db.DevicePushSubscriptions.Where(x => x.Id == device.Id).ExecuteDeleteAsync(ct);
                }
                catch (Exception) when (!ct.IsCancellationRequested)
                {
                    app.Logger.LogWarning("Web Push transport rejected a reminder.");
                }
            }
            if (accepted == 0)
                return Results.Json(new { message = "Ingen enhet kunde ta emot påminnelsen. Försök igen senare." }, statusCode: 502);
            reminder.AcceptedAt = DateTimeOffset.UtcNow;
            db.ReportNotices.Add(new ReportNotice { UserId = customerId, Message = $"Påminnelse från {agencyName}: Månadsrapport för {monthLabel} saknas. Öppna Taxora för att komplettera." });
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { message = $"Påminnelse för {monthLabel} skickad.", retryAt = reminder.CreatedAt + cooldown });
        }).RequireAuthorization().RequireRateLimiting("agency-invite");
    }
}
