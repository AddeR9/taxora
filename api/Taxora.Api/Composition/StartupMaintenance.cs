using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Connections;
using Taxora.Api.Data;

namespace Taxora.Api.Composition;

internal static class StartupMaintenance
{
    internal enum Mode { Normal, Migrate, ArchiveCheck, ArchiveApply, ArchiveInventory, MigrationInventory, StagingAccountingMigrate }

    internal static Mode ParseMode(string[] args)
    {
        var migrateOnly = args.Contains("--migrate-only", StringComparer.Ordinal);
        var migrationInventory = args.Contains("--migration-inventory", StringComparer.Ordinal);
        var stagingAccountingMigrate = args.Contains("--staging-accounting-migrate", StringComparer.Ordinal);
        var archiveCheck = args.Contains("--archive-check", StringComparer.Ordinal);
        var archiveApply = args.Contains("--archive-apply", StringComparer.Ordinal);
        var archiveInventory = args.Contains("--archive-inventory", StringComparer.Ordinal);
        if ((migrateOnly ? 1 : 0) + (archiveCheck ? 1 : 0) + (archiveApply ? 1 : 0) + (archiveInventory ? 1 : 0) + (migrationInventory ? 1 : 0) + (stagingAccountingMigrate ? 1 : 0) > 1)
            throw new InvalidOperationException("Choose exactly one maintenance mode.");
        return migrationInventory ? Mode.MigrationInventory : stagingAccountingMigrate ? Mode.StagingAccountingMigrate : migrateOnly ? Mode.Migrate : archiveCheck ? Mode.ArchiveCheck :
            archiveApply ? Mode.ArchiveApply : archiveInventory ? Mode.ArchiveInventory : Mode.Normal;
    }

    internal static WebApplicationBuilder CreateBuilder(string[] args, Mode mode)
    {
        var builder = WebApplication.CreateBuilder(args.Where(a =>
            a is not ("--migrate-only" or "--archive-check" or "--archive-apply" or "--archive-inventory" or "--migration-inventory" or "--staging-accounting-migrate")).ToArray());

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
        if (mode is Mode.MigrationInventory or Mode.StagingAccountingMigrate)
        {
            var target = builder.Configuration.GetConnectionString("TaxoraDb")
                ?? throw new InvalidOperationException("Migration database connection missing.");
            var options = new DbContextOptionsBuilder<TaxoraDb>().UseNpgsql(target).Options;
            await using var db = new TaxoraDb(options);
            // Compare canonical migration IDs, not the provider's enumeration
            // order. Still reject unknown IDs, holes and duplicate history.
            var known = db.Database.GetMigrations().OrderBy(id=>id,StringComparer.Ordinal).ToArray();
            var applied = (await db.Database.GetAppliedMigrationsAsync()).OrderBy(id=>id,StringComparer.Ordinal).ToArray();
            var pending = (await db.Database.GetPendingMigrationsAsync()).OrderBy(id=>id,StringComparer.Ordinal).ToArray();
            var unknown = applied.Except(known,StringComparer.Ordinal).ToArray();
            var missingPrefix = known.Take(applied.Length).Except(applied,StringComparer.Ordinal).ToArray();
            var exactPrefix = unknown.Length==0 && missingPrefix.Length==0 &&
                applied.Distinct(StringComparer.Ordinal).Count()==applied.Length &&
                known.Take(applied.Length).SequenceEqual(applied,StringComparer.Ordinal) &&
                known.Skip(applied.Length).SequenceEqual(pending,StringComparer.Ordinal);
            foreach(var id in unknown) Console.WriteLine($"UNKNOWN_APPLIED_MIGRATION {id}");
            foreach(var id in missingPrefix) Console.WriteLine($"MISSING_PREFIX_MIGRATION {id}");
            Console.WriteLine($"Accounting migration inventory: applied={applied.Length}; pending={pending.Length}; exact_prefix={exactPrefix}");
            foreach (var id in applied) Console.WriteLine($"APPLIED_MIGRATION {id}");
            foreach (var id in pending) Console.WriteLine($"PENDING_MIGRATION {id}");
            if (!exactPrefix) throw new InvalidOperationException("Unexpected database migration history.");
            if (mode == Mode.MigrationInventory) return;
            // Deliberate, narrowly scoped staging upgrade. Operator must verify
            // backup and quiescence before invoking this one-shot mode.
            const string baseline = "20261212180000_LockedCorrectionWithdrawal";
            string[] expected = [
                "20261212235000_JournalPersistenceFoundation",
                "20261213114000_JournalReversalPersistence",
                "20261213120000_JournalReplacementPersistence",
                "20261213140000_OrganizationAccountingProfiles",
                "20261213150000_BankLedgerMappings"];
            if (builder.Configuration["RAILWAY_ENVIRONMENT_ID"] != "77a0b6e9-011c-45c5-8ece-41a4e8c7c2fe" ||
                builder.Configuration["CashAccounting:AllowStagingUpgrade"] != "true" ||
                applied.LastOrDefault() != baseline || !pending.SequenceEqual(expected,StringComparer.Ordinal))
                throw new InvalidOperationException("Accounting upgrade refused: environment or expected migration baseline differs.");
            await db.Database.MigrateAsync();
            var after = (await db.Database.GetPendingMigrationsAsync()).ToArray();
            if(after.Length != 0) throw new InvalidOperationException("Migrations remain pending.");
            Console.WriteLine("ACCOUNTING_STAGING_UPGRADE_COMPLETE pending_after=0");
            return;
        }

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
