using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;
using WebPush;

namespace Taxora.Api.Notifications;

// Caller must own the transaction that resolves the original case. The inbox
// notice and optional push claim are persisted with that resolution.
public static class ReviewCompletionNotifications
{
    public static async Task AddAsync(TaxoraDb db,Guid org,Guid user,string message,CancellationToken ct,string kind="review_complete")
    {
        if(db.Database.CurrentTransaction is null)throw new InvalidOperationException("Review notice requires the resolution transaction.");
        if(!await db.OrganizationMembers.AnyAsync(m=>m.OrganizationId==org&&m.UserId==user,ct))return;
        var notice=new ReportNotice{UserId=user,Message=message};
        db.ReportNotices.Add(notice);
        await db.SaveChangesAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "ReviewCompletionPush" ("NoticeId","OrganizationId","UserId","CreatedAt","Kind")
            VALUES ({notice.Id},{org},{user},{notice.CreatedAt},{kind})
            """,ct);
    }
}

// Claim before transport for at-most-once attempts. The durable inbox is the
// source of truth if a device is offline, disabled or push transport fails.
public sealed class ReviewCompletionPushWorker(IServiceScopeFactory scopes,IConfiguration config,
    ILogger<ReviewCompletionPushWorker> logger):BackgroundService
{
    public sealed class Pending
    {
        public Guid NoticeId {get;set;}
        public Guid OrganizationId {get;set;}
        public Guid UserId {get;set;}
        public string Kind {get;set;}="review_complete";
    }
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(15),stoppingToken);
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(60));
        do
        {
            if(!(config.GetValue<bool>("BankIntake:Enabled")||config.GetValue<bool>("AccountingAI:LearnedPlacement"))||!PushEndpoints.Enabled(config))continue;
            try
            {
                await using var scope=scopes.CreateAsyncScope();
                var db=scope.ServiceProvider.GetRequiredService<TaxoraDb>();
                var now=DateTimeOffset.UtcNow;var recent=now.AddMinutes(-30);
                // Old notices remain in the inbox; don't deliver a stale push backlog.
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    UPDATE "ReviewCompletionPush" SET "HandledAt"={now} WHERE "HandledAt" IS NULL AND "CreatedAt"<{recent}
                    """,stoppingToken);
                var rows=await db.Database.SqlQuery<Pending>($"""
                    SELECT "NoticeId","OrganizationId","UserId","Kind" FROM "ReviewCompletionPush"
                    WHERE "HandledAt" IS NULL AND "CreatedAt">={recent} ORDER BY "CreatedAt" LIMIT 50
                    """).ToListAsync(stoppingToken);
                using var http=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(10)};
                using var client=new WebPushClient(http);
                var vapid=new VapidDetails(config["Push:Subject"],config["Push:PublicKey"],config["Push:PrivateKey"]);
                foreach(var row in rows)
                {
                    var claimed=await db.Database.ExecuteSqlInterpolatedAsync($"""
                        UPDATE "ReviewCompletionPush" SET "HandledAt"={now} WHERE "NoticeId"={row.NoticeId} AND "HandledAt" IS NULL
                        """,stoppingToken);
                    if(claimed!=1)continue;
                    async Task<bool> Visible()=>await db.ReportNotices.AnyAsync(n=>n.Id==row.NoticeId&&n.UserId==row.UserId&&n.ReadAt==null,stoppingToken)
                        &&await db.OrganizationMembers.AnyAsync(m=>m.OrganizationId==row.OrganizationId&&m.UserId==row.UserId,stoppingToken);
                    if(!await Visible())continue;
                    var devices=await db.DevicePushSubscriptions.AsNoTracking().Where(d=>d.UserId==row.UserId).Take(10).ToListAsync(stoppingToken);
                    var payload=JsonSerializer.Serialize(new{type=row.Kind is "placement_ready" or "action_needed"?row.Kind:"review_complete",noticeId=row.NoticeId});
                    foreach(var d in devices)
                    {
                        if(!PushEndpoints.ValidEndpoint(d.Endpoint))continue;
                        if(!await Visible())break;
                        try{await client.SendNotificationAsync(new PushSubscription(d.Endpoint,d.P256dh,d.Auth),payload,vapid,stoppingToken);}
                        catch(WebPushException ex) when(ex.StatusCode is HttpStatusCode.Gone or HttpStatusCode.NotFound)
                        {await db.DevicePushSubscriptions.Where(x=>x.Id==d.Id&&x.UserId==row.UserId).ExecuteDeleteAsync(stoppingToken);}
                        catch(Exception) when(!stoppingToken.IsCancellationRequested){logger.LogWarning("Review completion push transport failed.");}
                    }
                }
            }
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){break;}
            catch(Exception e){logger.LogWarning("Review completion push failed ({Type}).",e.GetType().Name);}
        }while(await timer.WaitForNextTickAsync(stoppingToken));
    }
}
