using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;

namespace Taxora.Api.Connections;

/// <summary>
/// Staging-only month collection over a private Railway worker. The browser
/// never receives XLS contents or tenant-scoped worker credentials. Retains
/// local API and all local empty-month/report logic unchanged.
/// </summary>
public static class AkarnetCloudReportEndpoints
{
    private static bool Enabled(IConfiguration cfg) =>
        string.Equals(cfg["AkarnetCloud:EnableLoginGrants"], "true",
            StringComparison.OrdinalIgnoreCase) &&
        string.Equals(cfg["AkarnetCloud:EnableReportCollection"], "true",
            StringComparison.OrdinalIgnoreCase) &&
        Encoding.UTF8.GetByteCount(cfg["AkarnetCloud:WorkerSecret"] ?? "") >= 32;

    private static bool TrustedWorker(HttpContext http, IConfiguration cfg)
    {
        if (!Enabled(cfg)) return false;
        var expected = cfg["AkarnetCloud:WorkerSecret"]!;
        var provided = http.Request.Headers["X-Taxora-Worker-Key"].ToString();
        return Encoding.UTF8.GetByteCount(provided) >= 32 &&
            CryptographicOperations.FixedTimeEquals(
                SHA256.HashData(Encoding.UTF8.GetBytes(expected)),
                SHA256.HashData(Encoding.UTF8.GetBytes(provided)));
    }

    private static bool ValidPeriod(DateOnly date)
    {
        if (date.Day != 1) return false;
        var stockholm = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,
            TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm"));
        var latest = new DateOnly(stockholm.Year, stockholm.Month, 1).AddMonths(-1);
        return date <= latest && date >= latest.AddMonths(-35);
    }

    private static async Task<bool> AuthorizedAsync(TaxoraDb db, Guid userId,
        Guid orgId, CancellationToken ct) =>
        await db.OrganizationMembers.AsNoTracking().AnyAsync(m =>
            m.UserId == userId && m.OrganizationId == orgId &&
            (m.Role == "owner" || m.Role == "admin"), ct);

    public static void MapAkarnetCloudReportEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/account/akarnet/cloud-sync");

        group.MapPost("/collect", async (HttpContext http, IAntiforgery csrf,
            IConfiguration cfg, TaxoraDb db, AkarnetCloudBrowserClient browser,
            CloudCollectRequest input, CancellationToken ct) =>
        {
            if (!Enabled(cfg)) return Results.StatusCode(503);
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest();
            if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
                return Results.Unauthorized();
            if (input is null || !DateOnly.TryParseExact(input.Period + "-01", "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var period) ||
                !ValidPeriod(period))
                return Results.BadRequest(new { message = "Välj en avslutad månad." });

            var memberships = await db.OrganizationMembers.AsNoTracking()
                .Where(m => m.UserId == userId)
                .Select(m => new { m.OrganizationId, m.Role }).Take(2).ToListAsync(ct);
            if (memberships.Count != 1 ||
                memberships[0].Role is not ("owner" or "admin"))
                return Results.Forbid();
            var orgId = memberships[0].OrganizationId;
            var center = await db.Organizations.AsNoTracking()
                .Where(x => x.Id == orgId).Select(x => x.SelectedReportingCenterId)
                .FirstOrDefaultAsync(ct);
            if (!string.Equals(center,"akarnet",StringComparison.OrdinalIgnoreCase))
                return Results.Conflict(new { message = "Välj Åkarnet först." });
            var connection = await db.ProviderConnections.AsNoTracking()
                .FirstOrDefaultAsync(x => x.OrganizationId == orgId &&
                    x.Provider == "akarnet", ct);
            if (connection is null || connection.Status != "connected" ||
                connection.ExternalIdentityFingerprint is null ||
                !await browser.HasSessionAsync(orgId, ct))
                return Results.Conflict(new {
                    message = "Åkarnet-sessionen saknas eller har gått ut. Anslut kontot igen."
                });

            // An interrupted remote job must not lock the customer's dashboard
            // forever. Never touch local Development runs.
            var cutoff = DateTimeOffset.UtcNow.AddMinutes(-10);
            await db.SyncRuns.Where(x => x.OrganizationId == orgId &&
                x.Provider == "akarnet" && x.Trigger == "manual_cloud" &&
                (x.State == "queued" || x.State == "fetching" ||
                 x.State == "validating") && x.UpdatedAt < cutoff)
                .ExecuteUpdateAsync(updates => updates
                    .SetProperty(x => x.State, "failed")
                    .SetProperty(x => x.FailureCode, "worker_interrupted")
                    .SetProperty(x => x.FinishedAt, (DateTimeOffset?)DateTimeOffset.UtcNow)
                    .SetProperty(x => x.UpdatedAt, DateTimeOffset.UtcNow), ct);

            if (await db.SyncRuns.AsNoTracking().AnyAsync(x =>
                x.OrganizationId == orgId && x.Provider == "akarnet" &&
                (x.State == "queued" || x.State == "awaiting_login" ||
                 x.State == "fetching" || x.State == "validating"), ct))
                return Results.Conflict(new {
                    message = "En hämtning pågår redan. Kontrollera rapportöversikten."
                });

            var run = new SyncRun { OrganizationId = orgId, Provider = "akarnet",
                Period = period, Trigger = "manual_cloud", State = "queued" };
            db.SyncRuns.Add(run);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException) {
                return Results.Conflict(new { message = "Hämtningen pågår redan." });
            }

            bool accepted;
            try {
                accepted = await browser.StartCollectionAsync(orgId,userId,run.Id,
                    input.Period,ct);
            } catch { accepted = false; }
            if (!accepted)
            {
                await db.SyncRuns.Where(x => x.Id == run.Id && x.State == "queued")
                    .ExecuteUpdateAsync(updates => updates
                        .SetProperty(x => x.State, "failed")
                        .SetProperty(x => x.FailureCode, "worker_unavailable")
                        .SetProperty(x => x.FinishedAt, (DateTimeOffset?)DateTimeOffset.UtcNow)
                        .SetProperty(x => x.UpdatedAt, DateTimeOffset.UtcNow), ct);
                return Results.StatusCode(503);
            }
            return Results.Accepted("/api/account/sync/activity",new {
                runId = run.Id, period = input.Period,
                message = "Åkarnet-hämtningen har startats på Railway."
            });
        }).RequireAuthorization().RequireRateLimiting("bridge-start");

        group.MapPost("/verify", async (HttpContext http, IConfiguration cfg,
            TaxoraDb db, VerifyCloudReportIdentity input, CancellationToken ct) =>
        {
            if (!TrustedWorker(http,cfg)) return Results.Unauthorized();
            if (input is null || input.OrganizationId == Guid.Empty ||
                input.UserId == Guid.Empty || input.RunId == Guid.Empty ||
                input.Email is null || input.Email.Length > 254 ||
                !Regex.IsMatch(input.Email, @"^[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}$"))
                return Results.BadRequest();
            if (!await AuthorizedAsync(db,input.UserId,input.OrganizationId,ct))
                return Results.Forbid();
            var run = await db.SyncRuns.AsNoTracking().AnyAsync(x =>
                x.Id == input.RunId && x.OrganizationId == input.OrganizationId &&
                x.Trigger == "manual_cloud" && x.Provider == "akarnet" &&
                (x.State == "queued" || x.State == "fetching"), ct);
            if (!run) return Results.Forbid();
            var key=cfg["Akarnet:IdentityHmacKey"] ?? "";
            if(Encoding.UTF8.GetByteCount(key)<32) return Results.StatusCode(503);
            var fingerprint=Convert.ToHexString(HMACSHA256.HashData(
                Encoding.UTF8.GetBytes(key),Encoding.UTF8.GetBytes(
                    "akarnet:"+input.Email.Trim().ToLowerInvariant()))).ToLowerInvariant();
            var matches=await db.ProviderConnections.AsNoTracking().AnyAsync(x=>
                x.Provider == "akarnet" && x.OrganizationId == input.OrganizationId &&
                x.Status == "connected" && x.ExternalIdentityFingerprint == fingerprint,ct);
            return matches ? Results.Ok(new { verified = true }) : Results.Forbid();
        });

        group.MapPost("/event", async (HttpContext http, IConfiguration cfg,
            TaxoraDb db, AkarnetCloudBrowserClient browser, CloudReportEvent input,
            CancellationToken ct) =>
        {
            if (!TrustedWorker(http,cfg)) return Results.Unauthorized();
            if (input is null || input.RunId == Guid.Empty ||
                input.OrganizationId == Guid.Empty || input.UserId == Guid.Empty ||
                !await AuthorizedAsync(db,input.UserId,input.OrganizationId,ct))
                return Results.Forbid();
            var run=await db.SyncRuns.SingleOrDefaultAsync(x=>x.Id == input.RunId &&
                x.OrganizationId == input.OrganizationId && x.Provider == "akarnet" &&
                x.Trigger == "manual_cloud",ct);
            if(run is null) return Results.NotFound();
            if(run.State is "completed" or "completed_empty")
                return input.Status == "downloaded"
                    ? Results.Ok(new { accepted = true }) : Results.Conflict();
            if(run.State == "failed") return Results.Conflict();
            if(input.Status == "fetching")
            {
                if(run.State!="queued") return Results.Conflict();
                run.State="fetching";
                run.UpdatedAt=DateTimeOffset.UtcNow;
                await db.SaveChangesAsync(ct);
                return Results.Ok(new { accepted = true });
            }
            if(input.Status == "failed")
            {
                if(input.Code is not ("account_mismatch" or
                    "session_expired_or_account_mismatch" or "session_expired" or
                    "invalid_input" or "invalid_period" or "invalid_artifact_format" or
                    "invalid_artifact_size" or "empty_search_no_response" or
                    "empty_search_not_visible" or "empty_search_wrong_period" or
                    "empty_search_filters_not_verified" or
                    "previous_month_control_failed" or
                    "interval_controls_not_verified" or
                    "search_filters_not_cleared" or
                    "missing_report_file" or "report_registration_failed" or
                    "run_not_authorized" or "export_failed"))
                    return Results.BadRequest();
                run.State="failed";
                run.FailureCode=input.Code;
                run.UpdatedAt=DateTimeOffset.UtcNow;
                run.FinishedAt=run.UpdatedAt;
                await db.SaveChangesAsync(ct);
                return Results.Ok(new { accepted = true });
            }
            if(input.Status != "downloaded" || run.State != "fetching" ||
                input.Extension is not (".xls" or ".xlsx") ||
                input.ByteLength is null or <= 0 or > 52428800 ||
                input.Sha256 is null || !Regex.IsMatch(input.Sha256, "^[a-f0-9]{64}$"))
                return Results.BadRequest();

            run.State="validating";
            run.UpdatedAt=DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);

            string? temp=null;
            try
            {
                var bytes=await browser.DownloadReportAsync(input.OrganizationId,
                    input.RunId,ct);
                if(bytes is null || bytes.LongLength!=input.ByteLength)
                    throw new InvalidDataException("invalid_report_size");
                var sha=Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                if(sha!=input.Sha256) throw new InvalidDataException("invalid_report_hash");
                temp=Path.Combine(Path.GetTempPath(),"taxora-cloud-"+Guid.NewGuid().ToString("N")+
                    input.Extension);
                await File.WriteAllBytesAsync(temp,bytes,ct);
                Array.Clear(bytes);
                var empty=AkarnetReportCalculator.IsVerifiedEmptyExport(temp,sha);
                var report=await db.MonthlyReports.SingleOrDefaultAsync(x =>
                    x.OrganizationId == input.OrganizationId && x.Period == run.Period &&
                    x.Source == "akarnet",ct);
                if (report is not null && await ManualAkarnetImport.KeepExistingManualAsync(db, input.OrganizationId, report.Id, sha, ct))
                {
                    run.State = "completed";
                    run.FinishedAt = run.UpdatedAt = DateTimeOffset.UtcNow;
                    await db.SaveChangesAsync(ct);
                    return Results.Ok(new { accepted = true });
                }
                if(empty && report is not null && await db.SourceDocuments.AnyAsync(
                    x=>x.OrganizationId == input.OrganizationId &&
                    x.MonthlyReportId == report.Id &&
                    x.ValidationStatus != "verified_empty",ct))
                    throw new InvalidDataException("conflicting_report_data");
                if(report is null)
                {
                    report=new MonthlyReport {OrganizationId=input.OrganizationId,
                        UserId=input.UserId,Period=run.Period,Source="akarnet",
                        Status=empty?"completed_empty":"pending_review"};
                    db.MonthlyReports.Add(report);
                }
                else if(!empty) report.Status="pending_review";
                else report.Status="completed_empty";

                db.SourceDocuments.Add(new SourceDocument {
                    OrganizationId=input.OrganizationId,SyncRunId=run.Id,
                    MonthlyReportId=report.Id,
                    FileName=$"akarnet_{run.Period:yyyy-MM}_{run.Id:N}{input.Extension}",
                    LocalStorageKey=$"cloud:{input.OrganizationId:N}:{run.Id:N}",
                    Sha256=sha,ByteLength=input.ByteLength.Value,
                    ValidationStatus=empty?"verified_empty":"pending_review"
                });
                run.State=empty?"completed_empty":"completed";
                run.UpdatedAt=DateTimeOffset.UtcNow;
                run.FinishedAt=run.UpdatedAt;
                var provider=await db.ProviderConnections.SingleOrDefaultAsync(x=>
                    x.OrganizationId==input.OrganizationId && x.Provider=="akarnet",ct);
                if(provider is not null) provider.LastSyncedAt=run.FinishedAt;
                var legacy=await db.AkarnetConnections.SingleOrDefaultAsync(x=>
                    x.OrganizationId==input.OrganizationId,ct);
                if(legacy is not null) legacy.LastExportedAt=run.FinishedAt;
                await db.SaveChangesAsync(ct);
                return Results.Ok(new { accepted = true });
            }
            catch(Exception ex) when(ex is InvalidDataException or IOException or
                UnauthorizedAccessException or FormatException or OverflowException or
                DbUpdateException)
            {
                db.ChangeTracker.Clear();
                var failedRun = await db.SyncRuns.SingleAsync(r => r.Id == input.RunId && r.OrganizationId == input.OrganizationId, ct);
                failedRun.State="failed"; failedRun.FailureCode=ex.Message == "conflicting_manual_report" ? "conflicting_report_data" : "invalid_report";
                failedRun.FinishedAt=DateTimeOffset.UtcNow;failedRun.UpdatedAt=failedRun.FinishedAt.Value;
                try { await db.SaveChangesAsync(ct); } catch { /* no false success */ }
                return Results.UnprocessableEntity(new { message = "Rapporten kunde inte verifieras." });
            }
            finally
            {
                if(temp is not null) try{File.Delete(temp);}catch{ /* ephemeral cleanup */ }
            }
        });
    }

    public sealed record CloudCollectRequest(string? Period);
    public sealed record VerifyCloudReportIdentity(Guid OrganizationId, Guid UserId,
        Guid RunId, string? Email);
    public sealed record CloudReportEvent(Guid OrganizationId,Guid UserId,Guid RunId,
        string? Status,string? Code,string? Sha256,long? ByteLength,string? Extension);
}
