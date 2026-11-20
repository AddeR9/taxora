using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Data;

namespace Taxora.Api.Reports;

public static class ReportMonth
{
    public static DateOnly LatestClosedMonth(DateTimeOffset now)
    {
        var sweden = TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm");
        var local = TimeZoneInfo.ConvertTime(now, sweden);
        return new DateOnly(local.Year, local.Month, 1).AddMonths(-1);
    }

    public static bool TryParse(string? value, out DateOnly month)
    {
        month = default;
        if (value is null || value.Length != 7 || value[4] != '-' ||
            !int.TryParse(value[..4], NumberStyles.None, CultureInfo.InvariantCulture, out var y) ||
            !int.TryParse(value[5..], NumberStyles.None, CultureInfo.InvariantCulture, out var m) ||
            y is < 2000 or > 9999 || m is < 1 or > 12)
            return false;
        month = new DateOnly(y, m, 1);
        return true;
    }

    // Exactly 12 completed months, inclusive of the latest closed month.
    public static bool InUserWindow(DateOnly month, DateTimeOffset now)
    {
        var latest = LatestClosedMonth(now);
        return month >= latest.AddMonths(-11) && month <= latest;
    }
}

public static class ReportSyncQueue
{
    private const string Source = "akarnet";

    public static bool HasVerifiedConnection(AkarnetConnection? connection) =>
        connection is { Status: "connected", ExternalAccountKey: not null } &&
        !string.IsNullOrWhiteSpace(connection.ExternalAccountKey);

    private static string WaitingStatus(AkarnetConnection? connection) =>
        HasVerifiedConnection(connection) ? "queued" :
        !string.IsNullOrWhiteSpace(connection?.ExternalAccountKey) ? "reauth_required" :
        "awaiting_connection";

    public static async Task<ReportSyncJob> QueueAsync(
        TaxoraDb db, Guid userId, DateOnly period, string requestSource, CancellationToken ct)
    {
        var existing = await db.ReportSyncJobs.FirstOrDefaultAsync(
            j => j.UserId == userId && j.Source == Source && j.Period == period, ct);
        // An in-flight request and a reauthentication wait are idempotent.
        // A user may explicitly request an already completed month again;
        // MonthlyReports remains untouched until new export is verified.
        if (existing is not null && existing.Status is
            "queued" or "running" or "reauth_required" or "awaiting_connection")
            return existing;

        var connection = await db.AkarnetConnections.AsNoTracking()
            .FirstOrDefaultAsync(c => c.UserId == userId, ct);
        var status = WaitingStatus(connection);
        var now = DateTimeOffset.UtcNow;

        if (existing is null)
        {
            existing = new ReportSyncJob
            {
                UserId = userId, Period = period, Status = status,
                RequestSource = requestSource, RequestedAt = now, UpdatedAt = now
            };
            db.ReportSyncJobs.Add(existing);
        }
        else
        {
            existing.Status = status;
            existing.RequestSource = requestSource;
            existing.RequestedAt = now;
            existing.UpdatedAt = now;
            existing.CompletedAt = null;
            existing.LastErrorCode = null;
            // Preserve AttemptCount and LastAttemptAt for audit/history.
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // The unique index is the final defense against concurrent requests.
            // Never claim that this request succeeded if another writer raced us.
            db.ChangeTracker.Clear();
            var concurrent = await db.ReportSyncJobs.AsNoTracking().FirstOrDefaultAsync(
                j => j.UserId == userId && j.Source == Source && j.Period == period, ct);
            if (concurrent is null) throw;
            return concurrent;
        }
        return existing;
    }

    // Invoke ONLY from a trusted server-side connector after verifying the SAME
    // authenticated Åkarnet identity. This method is intentionally not an HTTP endpoint.
    public static async Task<int> ResumeAfterVerifiedReauthenticationAsync(
        TaxoraDb db, Guid userId, CancellationToken ct)
    {
        var connection = await db.AkarnetConnections.AsNoTracking()
            .FirstOrDefaultAsync(c => c.UserId == userId, ct);
        if (!HasVerifiedConnection(connection)) return 0;
        var pending = await db.ReportSyncJobs.Where(j =>
            j.UserId == userId && j.Source == Source &&
            (j.Status == "reauth_required" || j.Status == "awaiting_connection"))
            .OrderBy(j => j.Period).ToListAsync(ct);
        foreach (var job in pending)
        {
            job.Status = "queued";
            job.UpdatedAt = DateTimeOffset.UtcNow;
            job.LastErrorCode = null;
        }
        await db.SaveChangesAsync(ct);
        return pending.Count;
    }
}

// Scheduler records the normal monthly request; it does not fetch anything.
// Designed to be idempotent when re-run. Do not mark any month completed here.
public sealed class MonthlyReportScheduler(IServiceScopeFactory scopes,
    ILogger<MonthlyReportScheduler> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Also schedule on API restart (for periods that were missed while offline).
        await ScheduleSafely(stoppingToken);
        using var timer = new PeriodicTimer(TimeSpan.FromHours(6));
        while (await timer.WaitForNextTickAsync(stoppingToken))
            await ScheduleSafely(stoppingToken);
    }

    private async Task ScheduleSafely(CancellationToken ct)
    {
        try
        {
            var sweden = TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm");
            var local = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, sweden);
            if (local.Day < 2) return;
            var period = ReportMonth.LatestClosedMonth(DateTimeOffset.UtcNow);
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<TaxoraDb>();
            // Only already-bound accounts have recurring scheduled requests.
            var userIds = await db.AkarnetConnections.AsNoTracking()
                .Where(c => c.ExternalAccountKey != null)
                .Select(c => c.UserId).ToListAsync(ct);
            foreach (var userId in userIds)
            {
                var hasReport = await db.MonthlyReports.AsNoTracking().AnyAsync(r =>
                    r.UserId == userId && r.Source == "akarnet" && r.Period == period &&
                    (r.Status == "completed" || r.Status == "completed_empty" ||
                     r.Status == "verified" || r.Status == "no_activity"), ct);
                if (hasReport) continue;
                var alreadyQueued = await db.ReportSyncJobs.AsNoTracking().AnyAsync(j =>
                    j.UserId == userId && j.Source == "akarnet" && j.Period == period, ct);
                if (!alreadyQueued)
                    await ReportSyncQueue.QueueAsync(db, userId, period, "scheduled", ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not schedule monthly Åkarnet report requests.");
        }
    }
}
