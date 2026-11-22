using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;

namespace Taxora.Api.Connections;

/// <summary>
/// LOCAL WINDOWS DEVELOPMENT ONLY. The API, Node and Chrome must run on the
/// same user desktop. This is not a cloud-hosted remote browser solution.
/// Only the API starts the child process; the browser cannot self-report identity.
/// No passwords, session cookies or external email addresses are persisted/logged.
/// </summary>
public sealed class LocalAkarnetBridge(
    IServiceScopeFactory scopes,
    IWebHostEnvironment host,
    IConfiguration config,
    IHostApplicationLifetime appLifetime,
    LocalAkarnetSessionVault sessionVault,
    ILogger<LocalAkarnetBridge> logger) : IHostedService
{
    private int _busy;
    // All processes started by the previous API lifetime are gone after restart.
    // Keep their audit rows, but allow a safe retry without waiting 15 minutes.
    private readonly DateTimeOffset _bridgeStartedAtUtc = DateTimeOffset.UtcNow;
    private static readonly HashSet<string> ActiveStates =
        ["queued", "awaiting_login", "fetching", "validating"];

    public bool Available => host.IsDevelopment() &&
        Encoding.UTF8.GetByteCount(config["Akarnet:IdentityHmacKey"] ?? "") >= 32 &&
        FindWorker() is not null;

    public bool HasSavedSession(Guid orgId) => Available && sessionVault.HasSavedSession(orgId);

    // Reconcile orphan jobs BEFORE the HTTP server accepts new requests.
    // Otherwise a stale 'awaiting_login' row could disable the Hämta button
    // indefinitely, preventing StartAsync from ever clearing the conflict.
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!host.IsDevelopment()) return;
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaxoraDb>();
        var abandoned = await db.SyncRuns.Where(x =>
            x.Provider == "akarnet" &&
            ActiveStates.Contains(x.State) &&
            x.CreatedAt < _bridgeStartedAtUtc).ToListAsync(cancellationToken);
        if (abandoned.Count == 0) return;

        var now = DateTimeOffset.UtcNow;
        foreach (var run in abandoned)
        {
            run.State = "failed";
            run.FailureCode = "worker_interrupted";
            run.FinishedAt = now;
            run.UpdatedAt = now;
        }
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Recovered {Count} unfinished local Åkarnet runs from a previous API process",
            abandoned.Count);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task<Guid> StartAsync(Guid userId, Guid orgId, DateOnly? requestedPeriod, CancellationToken ct)
    {
        var workerPath = FindWorker();
        if (!host.IsDevelopment() || workerPath is null)
            throw new InvalidOperationException("local_bridge_unavailable");

        var key = config["Akarnet:IdentityHmacKey"];
        if (Encoding.UTF8.GetByteCount(key ?? "") < 32)
            throw new InvalidOperationException("missing_hmac_secret");

        var lastClosed = LastClosedMonth();
        var period = requestedPeriod ?? lastClosed;
        var currentYear = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,
            TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm")).Year;
        if (period.Day != 1 || period > lastClosed || period.Year < currentYear - 2)
            throw new InvalidOperationException("invalid_period");

        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
            throw new InvalidOperationException("local_bridge_busy");

        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<TaxoraDb>();

            if (!await db.OrganizationMembers.AnyAsync(x => x.OrganizationId == orgId &&
                x.UserId == userId && (x.Role == "owner" || x.Role == "admin"), ct))
                throw new InvalidOperationException("not_organization_admin");

            // A local bridge job cannot survive its API process being restarted.
            // Reconcile unfinished jobs from previous lifetimes as interrupted,
            // preserving all data, files and audit history. Use CreatedAt rather
            // than only UpdatedAt so a fresh interrupted job doesn't block 15 min.
            // In this single-process local MVP, the current process owns _busy.
            var oldRuns = await db.SyncRuns.Where(x => x.OrganizationId == orgId &&
                x.Provider == "akarnet" && ActiveStates.Contains(x.State) &&
                x.CreatedAt < _bridgeStartedAtUtc).ToListAsync(ct);
            if (oldRuns.Count > 0)
            {
                var now = DateTimeOffset.UtcNow;
                foreach (var old in oldRuns)
                {
                    old.State = "failed";
                    old.FailureCode = "worker_interrupted";
                    old.UpdatedAt = now;
                    old.FinishedAt = now;
                }
                // CRITICAL: persist reconciliation before checking for active
                // jobs; otherwise AnyAsync reads the still-active database row.
                await db.SaveChangesAsync(ct);
            }

            if (await db.SyncRuns.AnyAsync(x => x.OrganizationId == orgId &&
                x.Provider == "akarnet" && ActiveStates.Contains(x.State), ct))
                throw new InvalidOperationException("sync_already_running");

            var connection = await db.AkarnetConnections.SingleOrDefaultAsync(
                x => x.UserId == userId, ct);
            if (connection is null)
            {
                connection = new AkarnetConnection { UserId = userId, OrganizationId = orgId };
                db.AkarnetConnections.Add(connection);
            }
            else if (connection.OrganizationId is Guid another && another != orgId)
                throw new InvalidOperationException("wrong_organization");
            connection.OrganizationId = orgId;
            var cachedSession = sessionVault.HasSavedSession(orgId);
            if (!cachedSession) connection.Status = "pending_auth";
            connection.UpdatedAt = DateTimeOffset.UtcNow;

            var trigger = connection.ExternalAccountKey is null
                ? "first_connection" : cachedSession ? "manual" : "reauthentication";
            var run = new SyncRun {
                OrganizationId = orgId,
                Provider = "akarnet",
                Period = period,
                Trigger = trigger,
                State = "queued"
            };
            db.SyncRuns.Add(run);
            await db.SaveChangesAsync(ct);

            // Work is process-bound and local. Lifetime cancellation prevents a
            // stranded child browser from surviving API shutdown.
            _ = Task.Run(() => ExecuteAsync(
                run.Id, userId, orgId, period, workerPath, key!,
                appLifetime.ApplicationStopping), CancellationToken.None);
            return run.Id;
        }
        catch
        {
            Interlocked.Exchange(ref _busy, 0);
            throw;
        }
    }

    private async Task ExecuteAsync(
        Guid runId, Guid userId, Guid orgId, DateOnly period,
        string workerPath, string hmacKey, CancellationToken stopping)
    {
        Process? process = null;
        var downloaded = false;
        var verifiedEmpty = false;
        var authorized = false;
        var ended = false;
        // One local Playwright job at a time. The worker allows up to five
        // minutes for a person to log in, so give the full job eight minutes.
        // A timed-out worker is stopped in finally before the bridge unlocks.
        using var jobTimeout = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        jobTimeout.CancelAfter(TimeSpan.FromMinutes(8));
        var jobCancellation = jobTimeout.Token;
        try
        {
            var repoRoot = Directory.GetParent(
                Directory.GetParent(Path.GetDirectoryName(workerPath)!)!.FullName)!.FullName;
            var outFolder = Path.Combine(repoRoot, ".local", "akarnet",
                "portal-import", orgId.ToString("N"), runId.ToString("N"));

            process = new Process
            {
                StartInfo = new ProcessStartInfo("node")
                {
                    WorkingDirectory = Path.GetDirectoryName(workerPath)!,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardInput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                },
                EnableRaisingEvents = true
            };
            process.StartInfo.ArgumentList.Add(workerPath);
            process.StartInfo.ArgumentList.Add(period.ToString("yyyy-MM"));
            process.StartInfo.ArgumentList.Add(outFolder);
            if (!process.Start()) throw new InvalidOperationException("browser_start_failed");

            // Only the in-process backend can decrypt the saved session. Send
            // it over the child process stdin pipe, never via argv or logs.
            var storageState = sessionVault.TryLoad(orgId);
            await process.StandardInput.WriteLineAsync(
                JsonSerializer.Serialize(new { storageState }));
            await process.StandardInput.FlushAsync();

            // Drain stderr to prevent pipe backpressure, but never log output:
            // external webpages and exceptions may contain private information.
            var drainErrors = process.StandardError.ReadToEndAsync(jobCancellation);

            while (!jobCancellation.IsCancellationRequested)
            {
                var line = await process.StandardOutput.ReadLineAsync(jobCancellation);
                if (line is null) break;
                if (line.Length > 1024 * 1024) throw new InvalidOperationException("worker_protocol_error");

                using var message = JsonDocument.Parse(line);
                var root = message.RootElement;
                var kind = ReadString(root, "type");
                if (kind == "diagnostic")
                {
                    // Strict allowlist: never log raw worker content or session data.
                    var step = ReadString(root, "step");
                    var result = ReadString(root, "result");
                    var steps = new HashSet<string> {
                        "worker_started", "saved_session", "identity_verified",
                        "period_selected", "search_started", "search_clicked",
                        "summary_not_found", "post_response", "no_results_text",
                        "other_period", "filters", "filter_detail", "empty_verified", "summary_found",
                        "post_search_identity_verified", "empty_result_confirmed",
                        "worker_error"
                    };
                    var values = new HashSet<string> {
                        "", "previous_month", "historical_interval", "valid",
                        "login_needed", "ok", "unverified", "present", "missing",
                        "found", "not_found", "verified", "empty_search_no_response",
                        "empty_search_not_visible", "empty_search_wrong_period",
                        "empty_search_filters_not_verified", "empty_month_not_verified",
                        "export_failed", "account_mismatch", "invalid_input",
                        "login_failed_or_timeout", "period_not_verified",
                        "interval_controls_not_verified", "text_filter_present",
                        "all_radio_unverified", "radio_group_ambiguous",
                        "checkbox_filter_present", "service_selector_missing",
                        "service_filter_present", "nondate_text_field_present",
                        "date_field_value_unverified"
                    };
                    if (steps.Contains(step) && values.Contains(result))
                        logger.LogInformation("[Taxora Åkarnet Debug] {Step} {Result}", step, result);
                }
                else if (kind == "awaiting_login")
                {
                    await SetRunState(runId, "awaiting_login");
                }
                else if (kind == "session_expired")
                {
                    sessionVault.Revoke(orgId);
                    await MarkReauthenticationRequiredAsync(orgId);
                    await SetRunState(runId, "awaiting_login");
                }
                else if (kind == "authenticated")
                {
                    var email = ReadString(root, "email");
                    authorized = await VerifyAndBindAsync(orgId, userId, email, hmacKey);
                    await process.StandardInput.WriteLineAsync(
                        authorized ? "{\"allow\":true}" : "{\"allow\":false}");
                    await process.StandardInput.FlushAsync();
                    if (!authorized)
                        throw new InvalidOperationException("account_mismatch");
                }
                else if (kind == "session_state")
                {
                    if (!authorized || ended)
                        throw new InvalidOperationException("worker_protocol_error");
                    sessionVault.Save(orgId, root.GetProperty("state"));
                }
                else if (kind == "fetching")
                {
                    if (!authorized) throw new InvalidOperationException("worker_protocol_error");
                    await SetRunState(runId, "fetching");
                }
                else if (kind == "downloaded")
                {
                    if (!authorized || downloaded) throw new InvalidOperationException("worker_protocol_error");
                    await SetRunState(runId, "validating");
                    var file = ReadString(root, "path");
                    var reportedHash = ReadString(root, "sha256");
                    var reportedBytes = root.GetProperty("bytes").GetInt64();
                    verifiedEmpty = await RegisterDownloadAsync(runId, userId, orgId, period,
                        file, outFolder, repoRoot, reportedHash, reportedBytes);
                    downloaded = true;
                }
                else if (kind == "empty_verified")
                {
                    if (!authorized || downloaded || verifiedEmpty)
                        throw new InvalidOperationException("worker_protocol_error");
                    await SetRunState(runId, "validating");
                    logger.LogInformation("[Taxora Åkarnet Debug] empty_registration started");
                    await RegisterVerifiedEmptyMonthAsync(runId, userId, orgId, period);
                    verifiedEmpty = true;
                    logger.LogInformation("[Taxora Åkarnet Debug] empty_registration completed");
                }
                else if (kind == "completed")
                {
                    if (!downloaded && !verifiedEmpty)
                        throw new InvalidOperationException("missing_report_file");
                    if (!verifiedEmpty) await FinishSuccessAsync(runId, orgId);
                    ended = true;
                }
                else if (kind == "failed")
                {
                    var safeCode = AllowedErrorCode(ReadString(root, "code"));
                    logger.LogWarning("[Taxora Åkarnet Debug] worker_reported_failure {Code}", safeCode);
                    await FailAsync(runId, safeCode);
                    ended = true;
                }
                else throw new InvalidOperationException("worker_protocol_error");
            }
            await process.WaitForExitAsync(jobCancellation);
            await drainErrors;
            if (!ended || process.ExitCode != 0)
                await FailAsync(runId, "worker_interrupted");
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            await FailAsync(runId, "worker_interrupted");
        }
        catch (OperationCanceledException) when (jobCancellation.IsCancellationRequested)
        {
            logger.LogWarning("Åkarnet local bridge timed out for sync {SyncRunId}", runId);
            await FailAsync(runId, "worker_timeout");
        }
        catch (Exception ex)
        {
            logger.LogWarning("[Taxora Åkarnet Debug] bridge_exception type={ExceptionType} code={ErrorCode}",
                ex.GetType().Name, ex is InvalidOperationException
                    ? AllowedErrorCode(ex.Message) : "worker_failed");
            await FailAsync(runId, ex is InvalidOperationException
                ? AllowedErrorCode(ex.Message) : "worker_failed");
        }
        finally
        {
            if (process is not null)
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                catch { /* Already closed. */ }
                process.Dispose();
            }
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    private async Task MarkReauthenticationRequiredAsync(Guid orgId)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaxoraDb>();
        var connection = await db.AkarnetConnections.FirstOrDefaultAsync(
            x => x.OrganizationId == orgId);
        if (connection is not null)
        {
            connection.Status = "reauth_required";
            connection.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }
    }

    private async Task<bool> VerifyAndBindAsync(
        Guid orgId, Guid userId, string email, string hmacKey)
    {
        var normalized = email.Trim().ToLowerInvariant();
        if (!System.Text.RegularExpressions.Regex.IsMatch(normalized,
            @"^[a-z0-9._%+\-]+@[a-z0-9.\-]+\.[a-z]{2,}$")) return false;

        var fingerprint = Convert.ToHexString(
            HMACSHA256.HashData(Encoding.UTF8.GetBytes(hmacKey),
                Encoding.UTF8.GetBytes("akarnet:" + normalized))).ToLowerInvariant();

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaxoraDb>();

        // A bound Åkarnet identity cannot be used by a different taxi company.
        if (await db.ProviderConnections.AnyAsync(x => x.Provider == "akarnet" &&
            x.ExternalIdentityFingerprint == fingerprint && x.OrganizationId != orgId))
            return false;

        var provider = await db.ProviderConnections.SingleOrDefaultAsync(
            x => x.OrganizationId == orgId && x.Provider == "akarnet");
        if (provider?.ExternalIdentityFingerprint is string stored &&
            stored != fingerprint) return false;
        if (provider is null)
        {
            provider = new ProviderConnection { OrganizationId = orgId, Provider = "akarnet" };
            db.ProviderConnections.Add(provider);
        }

        var legacy = await db.AkarnetConnections.SingleOrDefaultAsync(
            x => x.UserId == userId);
        if (legacy is null || legacy.OrganizationId != orgId ||
            (legacy.ExternalAccountKey is not null &&
             legacy.ExternalAccountKey != fingerprint)) return false;

        provider.IdentityType = "akarnet_authenticated_header_email";
        provider.ExternalIdentityFingerprint = fingerprint;
        provider.Status = "connected";
        provider.LastAuthenticatedAt = DateTimeOffset.UtcNow;
        legacy.ExternalAccountKey = fingerprint;
        legacy.LastAuthenticatedAt = DateTimeOffset.UtcNow;
        legacy.UpdatedAt = DateTimeOffset.UtcNow;
        legacy.Status = "connected";
        // The encrypted local session vault is updated only after this
        // authenticated identity is confirmed by the server.
        await db.SaveChangesAsync();
        return true;
    }

    private async Task<bool> RegisterDownloadAsync(
        Guid runId, Guid userId, Guid orgId, DateOnly period,
        string filePath, string expectedFolder, string repoRoot,
        string expectedHash, long expectedBytes)
    {
        var full = Path.GetFullPath(filePath);
        var folder = Path.GetFullPath(expectedFolder).TrimEnd(Path.DirectorySeparatorChar);
        if (!full.StartsWith(folder + Path.DirectorySeparatorChar,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) ||
            !File.Exists(full)) throw new InvalidOperationException("invalid_artifact_path");

        var extension = Path.GetExtension(full).ToLowerInvariant();
        if (extension != ".xls" && extension != ".xlsx")
            throw new InvalidOperationException("invalid_artifact_format");

        var info = new FileInfo(full);
        if (info.Length <= 0 || info.Length > 50 * 1024 * 1024 ||
            info.Length != expectedBytes)
            throw new InvalidOperationException("invalid_artifact_size");

        await using var input = File.OpenRead(full);
        var actual = Convert.ToHexString(
            await SHA256.HashDataAsync(input)).ToLowerInvariant();
        if (!string.Equals(actual, expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("invalid_artifact_hash");

        bool isEmpty;
        try { isEmpty = AkarnetReportCalculator.IsVerifiedEmptyExport(full, actual); }
        catch (InvalidDataException) { throw new InvalidOperationException("invalid_artifact_format"); }
        // Nonempty exports retain the existing calculation and review workflow.

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaxoraDb>();
        var run = await db.SyncRuns.SingleAsync(x => x.Id == runId &&
            x.OrganizationId == orgId);
        var report = await db.MonthlyReports.SingleOrDefaultAsync(x =>
            x.OrganizationId == orgId && x.Period == period && x.Source == "akarnet");
        // An empty re-export must not overwrite an earlier report containing transactions.
        if (isEmpty && report is not null && await db.SourceDocuments.AnyAsync(
            x => x.OrganizationId == orgId && x.MonthlyReportId == report.Id &&
                x.ValidationStatus != "verified_empty"))
            throw new InvalidOperationException("conflicting_report_data");
        if (report is null)
        {
            report = new MonthlyReport {
                OrganizationId = orgId,
                UserId = userId,
                Period = period,
                Source = "akarnet",
                Status = isEmpty ? "completed_empty" : "pending_review"
            };
            db.MonthlyReports.Add(report);
        }
        else report.Status = isEmpty ? "completed_empty" : "pending_review";

        if (isEmpty)
        {
            run.State = "completed_empty";
            run.UpdatedAt = DateTimeOffset.UtcNow;
            run.FinishedAt = run.UpdatedAt;
            var provider = await db.ProviderConnections.SingleOrDefaultAsync(x =>
                x.OrganizationId == orgId && x.Provider == "akarnet");
            if (provider is not null) provider.LastSyncedAt = run.FinishedAt;
        }
        db.SourceDocuments.Add(new SourceDocument {
            OrganizationId = orgId,
            SyncRunId = runId,
            MonthlyReportId = report.Id,
            FileName = Path.GetFileName(full),
            LocalStorageKey = Path.GetRelativePath(repoRoot, full).Replace('\\', '/'),
            Sha256 = actual,
            ByteLength = info.Length,
            ValidationStatus = isEmpty ? "verified_empty" : "pending_review"
        });
        await db.SaveChangesAsync();
        return isEmpty;
    }

    /// <summary>
    /// Only a fresh unfiltered Åkarnet report POST for the expected previous month
    /// can confirm zero activity. Never override an earlier real report file.
    /// </summary>
    private async Task RegisterVerifiedEmptyMonthAsync(
        Guid runId, Guid userId, Guid orgId, DateOnly period)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaxoraDb>();
        var run = await db.SyncRuns.SingleAsync(x =>
            x.Id == runId && x.OrganizationId == orgId && x.Period == period);
        if (run.State != "validating")
            throw new InvalidOperationException("worker_protocol_error");

        var report = await db.MonthlyReports.SingleOrDefaultAsync(x =>
            x.OrganizationId == orgId && x.Period == period && x.Source == "akarnet");

        if (report is not null && await db.SourceDocuments.AnyAsync(
            x => x.OrganizationId == orgId && x.MonthlyReportId == report.Id))
            throw new InvalidOperationException("conflicting_report_data");

        if (report is null)
        {
            report = new MonthlyReport {
                OrganizationId = orgId,
                UserId = userId,
                Period = period,
                Source = "akarnet",
                Status = "completed_empty"
            };
            db.MonthlyReports.Add(report);
        }
        else report.Status = "completed_empty";

        run.State = "completed_empty";
        run.UpdatedAt = DateTimeOffset.UtcNow;
        run.FinishedAt = run.UpdatedAt;
        var provider = await db.ProviderConnections.SingleOrDefaultAsync(x =>
            x.OrganizationId == orgId && x.Provider == "akarnet");
        if (provider is not null) provider.LastSyncedAt = run.FinishedAt;
        // LastExportedAt is not touched because no Excel file exists.
        await db.SaveChangesAsync();
    }

    private async Task FinishSuccessAsync(Guid runId, Guid orgId)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaxoraDb>();
        var run = await db.SyncRuns.SingleAsync(x => x.Id == runId &&
            x.OrganizationId == orgId);
        run.State = "completed";
        run.UpdatedAt = DateTimeOffset.UtcNow;
        run.FinishedAt = run.UpdatedAt;
        var provider = await db.ProviderConnections.SingleOrDefaultAsync(x =>
            x.OrganizationId == orgId && x.Provider == "akarnet");
        if (provider is not null) provider.LastSyncedAt = run.FinishedAt;
        var connection = await db.AkarnetConnections.SingleOrDefaultAsync(
            x => x.OrganizationId == orgId);
        if (connection is not null) connection.LastExportedAt = run.FinishedAt;
        await db.SaveChangesAsync();
    }

    private async Task SetRunState(Guid runId, string state)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaxoraDb>();
        var run = await db.SyncRuns.FindAsync(runId);
        if (run is null || run.State is "completed" or "completed_empty" or "failed") return;
        run.State = state;
        run.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
    }

    private async Task FailAsync(Guid runId, string code)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<TaxoraDb>();
            var run = await db.SyncRuns.FindAsync(runId);
            if (run is null || run.State is "completed" or "completed_empty" or "failed") return;
            run.State = "failed";
            run.FailureCode = AllowedErrorCode(code);
            run.FinishedAt = DateTimeOffset.UtcNow;
            run.UpdatedAt = run.FinishedAt.Value;
            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            logger.LogError("Failed to mark sync {RunId} as failed: {ExceptionType}",
                runId, ex.GetType().Name);
        }
    }

    private static string AllowedErrorCode(string? value) => value switch
    {
        "account_mismatch" => "account_mismatch",
        "invalid_input" => "invalid_input",
        "invalid_artifact_path" or "invalid_artifact_size" or
            "invalid_artifact_format" or "invalid_artifact_hash" => "invalid_report",
        "period_not_verified" => "period_not_verified",
        "empty_month_not_verified" => "empty_month_not_verified",
        "empty_search_no_response" => "empty_search_no_response",
        "empty_search_not_visible" => "empty_search_not_visible",
        "empty_search_wrong_period" => "empty_search_wrong_period",
        "empty_search_filters_not_verified" => "empty_search_filters_not_verified",
        "conflicting_report_data" => "conflicting_report_data",
        "login_failed_or_timeout" => "login_failed_or_timeout",
        "missing_report_file" => "missing_report_file",
        "interval_controls_not_verified" => "interval_controls_not_verified",
        "invalid_storage_state" => "invalid_storage_state",
        "worker_interrupted" => "worker_interrupted",
        "worker_timeout" => "worker_timeout",
        _ => "worker_failed"
    };

    private static string ReadString(JsonElement root, string key) =>
        root.TryGetProperty(key, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString() ?? "" : "";

    private static DateOnly LastClosedMonth()
    {
        // TimeZoneInfo's IANA ID is supported across modern .NET/Windows.
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm");
        var now = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone);
        return new DateOnly(now.Year, now.Month, 1).AddMonths(-1);
    }

    private string? FindWorker()
    {
        foreach (var startingPath in new[] { host.ContentRootPath, AppContext.BaseDirectory })
        {
            for (var current = new DirectoryInfo(startingPath);
                current is not null; current = current.Parent)
            {
                var file = Path.Combine(current.FullName, "integrations", "akarnet", "portal-worker.mjs");
                if (File.Exists(file)) return Path.GetFullPath(file);
            }
        }
        return null;
    }
}
