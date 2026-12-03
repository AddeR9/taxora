using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Connections;
using Taxora.Api.Data;

namespace Taxora.Api.Composition;

internal static class StartupMaintenance
{
    internal enum Mode { Normal, Migrate, ArchiveCheck, ArchiveApply, ArchiveInventory }

    internal static Mode ParseMode(string[] args)
    {
        var migrateOnly = args.Contains("--migrate-only", StringComparer.Ordinal);
        var archiveCheck = args.Contains("--archive-check", StringComparer.Ordinal);
        var archiveApply = args.Contains("--archive-apply", StringComparer.Ordinal);
        var archiveInventory = args.Contains("--archive-inventory", StringComparer.Ordinal);
        if ((migrateOnly ? 1 : 0) + (archiveCheck ? 1 : 0) + (archiveApply ? 1 : 0) + (archiveInventory ? 1 : 0) > 1)
            throw new InvalidOperationException("Choose exactly one maintenance mode.");
        return migrateOnly ? Mode.Migrate : archiveCheck ? Mode.ArchiveCheck :
            archiveApply ? Mode.ArchiveApply : archiveInventory ? Mode.ArchiveInventory : Mode.Normal;
    }

    internal static WebApplicationBuilder CreateBuilder(string[] args, Mode mode)
    {
        var builder = WebApplication.CreateBuilder(args.Where(a =>
            a is not ("--migrate-only" or "--archive-check" or "--archive-apply" or "--archive-inventory")).ToArray());

        // Read the platform port directly, without shell expansion of the Docker command.
        // Explicit --urls / ASPNETCORE_URLS remain authoritative for local and test runs.
        if (mode == Mode.Normal &&
            string.IsNullOrWhiteSpace(builder.Configuration["urls"]) &&
            builder.Configuration["PORT"] is { Length: > 0 } platformPort)
        {
            if (!int.TryParse(platformPort, System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out var port) || port is < 1 or > 65535)
                throw new InvalidOperationException("Invalid platform PORT.");
            builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
        }
        return builder;
    }

    internal static async Task RunAsync(WebApplicationBuilder builder, Mode mode)
    {
        var archiveInventory = mode == Mode.ArchiveInventory;
        var archiveCheck = mode == Mode.ArchiveCheck;
        var archiveApply = mode == Mode.ArchiveApply;
        var migrateOnly = mode == Mode.Migrate;
        if (archiveInventory)
        {
            var target = builder.Configuration.GetConnectionString("TaxoraDb")
                ?? throw new InvalidOperationException("Archive database connection missing.");
            var options = new DbContextOptionsBuilder<TaxoraDb>().UseNpgsql(target).Options;
            await using var db = new TaxoraDb(options);
            await LegacyReportArchive.InventoryAsync(db, CancellationToken.None);
            return;
        }

        if (archiveCheck || archiveApply)
        {
            var target = builder.Configuration.GetConnectionString("TaxoraDb")
                ?? throw new InvalidOperationException("Archive database connection missing.");
            if (archiveApply && builder.Configuration["LegacyArchive:AllowApply"] != "true")
                throw new InvalidOperationException("Archive writes require LegacyArchive:AllowApply=true after backup and writer shutdown.");
            var options = new DbContextOptionsBuilder<TaxoraDb>().UseNpgsql(target).Options;
            await using var db = new TaxoraDb(options);
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
            await LegacyReportArchive.RunAsync(db, builder.Environment,
                new LegacyCloudReportReader(http, builder.Configuration),
                new S3AccountingObjectStore(builder.Configuration), archiveApply, CancellationToken.None);
            return;
        }

        // Explicit one-shot EF migrator for staging maintenance services.
        // Never auto-migrates at application startup. Must be run deliberately,
        // against a verified database, after backup for non-empty environments.
        if (migrateOnly)
        {
            var target = builder.Configuration.GetConnectionString("TaxoraDb")
                ?? throw new InvalidOperationException("Migration database connection missing.");
            var options = new DbContextOptionsBuilder<TaxoraDb>().UseNpgsql(target).Options;
            await using var migrationDb = new TaxoraDb(options);
            var pendingBefore = (await migrationDb.Database.GetPendingMigrationsAsync()).Count();
            await migrationDb.Database.MigrateAsync();
            var pendingAfter = (await migrationDb.Database.GetPendingMigrationsAsync()).Count();
            Console.WriteLine($"Taxora staging migration check: pending_before={pendingBefore}, pending_after={pendingAfter}");
            if (pendingAfter != 0) throw new InvalidOperationException("Migrations remain pending.");
            return;
        }
    }
}
