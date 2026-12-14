using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Connections;
using Taxora.Api.Data;

namespace Taxora.Api.Composition;

internal static class StartupMaintenance
{
    internal enum Mode { Normal, Migrate, ArchiveCheck, ArchiveApply, ArchiveInventory, MigrationInventory, StagingAccountingMigrate, StagingTaxiIncomeMigrate, StagingTaxiJournalMigrate, StagingBankIntakeMigrate, AccountingPilotInventory }

    internal static Mode ParseMode(string[] args)
    {
        var pilotInventory = args.Contains("--accounting-pilot-inventory", StringComparer.Ordinal);
        var migrateOnly = args.Contains("--migrate-only", StringComparer.Ordinal);
        var migrationInventory = args.Contains("--migration-inventory", StringComparer.Ordinal);
        var stagingAccountingMigrate = args.Contains("--staging-accounting-migrate", StringComparer.Ordinal);
        var stagingTaxiIncomeMigrate = args.Contains("--staging-taxi-income-migrate", StringComparer.Ordinal);
        var stagingTaxiJournalMigrate = args.Contains("--staging-taxi-journal-migrate", StringComparer.Ordinal);
        var stagingBankIntakeMigrate = args.Contains("--staging-bank-intake-migrate", StringComparer.Ordinal);
        var archiveCheck = args.Contains("--archive-check", StringComparer.Ordinal);
        var archiveApply = args.Contains("--archive-apply", StringComparer.Ordinal);
        var archiveInventory = args.Contains("--archive-inventory", StringComparer.Ordinal);
        if ((migrateOnly ? 1 : 0) + (archiveCheck ? 1 : 0) + (archiveApply ? 1 : 0) + (archiveInventory ? 1 : 0) + (migrationInventory ? 1 : 0) + (stagingAccountingMigrate ? 1 : 0) + (stagingTaxiIncomeMigrate ? 1 : 0) + (stagingTaxiJournalMigrate ? 1 : 0) + (pilotInventory ? 1 : 0) + (stagingBankIntakeMigrate ? 1 : 0) > 1)
            throw new InvalidOperationException("Choose exactly one maintenance mode.");
        return stagingBankIntakeMigrate ? Mode.StagingBankIntakeMigrate : pilotInventory ? Mode.AccountingPilotInventory : migrationInventory ? Mode.MigrationInventory : stagingAccountingMigrate ? Mode.StagingAccountingMigrate : stagingTaxiIncomeMigrate ? Mode.StagingTaxiIncomeMigrate : stagingTaxiJournalMigrate ? Mode.StagingTaxiJournalMigrate : migrateOnly ? Mode.Migrate : archiveCheck ? Mode.ArchiveCheck :
            archiveApply ? Mode.ArchiveApply : archiveInventory ? Mode.ArchiveInventory : Mode.Normal;
    }

    internal static WebApplicationBuilder CreateBuilder(string[] args, Mode mode)
    {
        var builder = WebApplication.CreateBuilder(args.Where(a =>
            a is not ("--migrate-only" or "--archive-check" or "--archive-apply" or "--archive-inventory" or "--migration-inventory" or "--staging-accounting-migrate" or "--staging-taxi-income-migrate" or "--staging-taxi-journal-migrate" or "--accounting-pilot-inventory" or "--staging-bank-intake-migrate")).ToArray());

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
        if (mode == Mode.AccountingPilotInventory)
        {
            await AccountingPilotInventory.RunAsync(builder);
            return;
        }
        if (mode is Mode.MigrationInventory or Mode.StagingAccountingMigrate or Mode.StagingTaxiIncomeMigrate or Mode.StagingTaxiJournalMigrate or Mode.StagingBankIntakeMigrate)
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
            // The pre-existing raw-SQL merchant migration was deployed on
            // staging before its feature branch was integrated. Check the
            // table contract without reading or logging merchant data.
            if (applied.Contains("20261201090000_SharedMerchantKnowledge",StringComparer.Ordinal))
            {
                var merchantSchema = await db.Database.SqlQueryRaw<bool>("""
                    SELECT (
                        (SELECT count(*) FROM information_schema.columns
                         WHERE table_schema=current_schema() AND table_name='SharedMerchantVersions')=6
                        AND (SELECT count(*) FROM information_schema.columns
                         WHERE table_schema=current_schema() AND table_name='SharedMerchantVersions'
                         AND is_nullable='NO' AND (
                            (column_name='Alias' AND data_type='character varying' AND character_maximum_length=80) OR
                            (column_name='Category' AND data_type='character varying' AND character_maximum_length=40) OR
                            (column_name='Version' AND data_type='integer') OR
                            (column_name='Active' AND data_type='boolean') OR
                            (column_name='ActorId' AND data_type='uuid') OR
                            (column_name='CreatedAt' AND data_type='timestamp with time zone')
                         ))=6
                        AND EXISTS (
                            SELECT 1 FROM pg_constraint
                            WHERE conrelid=to_regclass('"SharedMerchantVersions"') AND contype='p'
                              AND pg_get_constraintdef(oid)='PRIMARY KEY ("Alias", "Version")'
                        )
                    ) AS "Value"
                    """).SingleAsync();
                Console.WriteLine($"HISTORICAL_MERCHANT_SCHEMA_VALID {merchantSchema}");
                if (!merchantSchema) throw new InvalidOperationException("Historical merchant schema differs from preserved migration.");
            }
            if (mode == Mode.MigrationInventory) return;
            if (mode == Mode.StagingBankIntakeMigrate)
            {
                const string expectedIntake = "20261214150000_BankFormatIntake";
                const string expectedInstitute = "20261214181000_BankFormatInstituteHint";
                // Additive upgrade on an already populated intake schema. Do not
                // require empty intake tables or modify existing accounting data.
                if (applied.LastOrDefault()==expectedIntake &&
                    pending.SequenceEqual(new[]{expectedInstitute},StringComparer.Ordinal))
                {
                    if (builder.Configuration["RAILWAY_ENVIRONMENT_ID"] != "77a0b6e9-011c-45c5-8ece-41a4e8c7c2fe" ||
                        builder.Configuration["BankIntake:AllowStagingUpgrade"] != "true")
                        throw new InvalidOperationException("Bank institute upgrade refused: environment or opt-in differs.");
                    await db.Database.MigrateAsync(expectedInstitute);
                    var afterInstitute = (await db.Database.GetAppliedMigrationsAsync()).OrderBy(id=>id,StringComparer.Ordinal).ToArray();
                    if (!afterInstitute.SequenceEqual(known,StringComparer.Ordinal) || (await db.Database.GetPendingMigrationsAsync()).Any())
                        throw new InvalidOperationException("Bank institute migration verification failed.");
                    Console.WriteLine("BANK_INSTITUTE_STAGING_UPGRADE_COMPLETE pending_after=0");
                    return;
                }
                if (builder.Configuration["RAILWAY_ENVIRONMENT_ID"] != "77a0b6e9-011c-45c5-8ece-41a4e8c7c2fe" ||
                    builder.Configuration["BankIntake:AllowStagingUpgrade"] != "true" ||
                    applied.Length != 57 || applied.LastOrDefault() != "20261213220000_TaxiJournalReplacement" ||
                    !pending.SequenceEqual(new[]{expectedIntake},StringComparer.Ordinal))
                    throw new InvalidOperationException("Bank intake upgrade refused: environment or expected migration baseline differs.");
                await db.Database.MigrateAsync(expectedIntake);
                var afterIntake = (await db.Database.GetAppliedMigrationsAsync()).OrderBy(id=>id,StringComparer.Ordinal).ToArray();
                if (!afterIntake.SequenceEqual(known,StringComparer.Ordinal) || (await db.Database.GetPendingMigrationsAsync()).Any())
                    throw new InvalidOperationException("Bank intake migration history verification failed.");
                var empty = await db.Database.SqlQueryRaw<bool>("""
                    SELECT (NOT EXISTS (SELECT 1 FROM "BankIntakeCases")
                        AND NOT EXISTS (SELECT 1 FROM "BankImportFormatVersions")
                        AND NOT EXISTS (SELECT 1 FROM "BankIntakeAccountBindings")
                        AND NOT EXISTS (SELECT 1 FROM "ReviewCompletionPush")) AS "Value"
                    """).SingleAsync();
                if(!empty)throw new InvalidOperationException("Unexpected records after intake schema upgrade.");
                Console.WriteLine("BANK_INTAKE_STAGING_UPGRADE_COMPLETE applied=58 pending_after=0");
                return;
            }
            if (mode == Mode.StagingTaxiJournalMigrate)
            {
                // Independent staging-only opt-in for the three new journal migrations.
                string[] expectedJournal = ["20261213200000_TaxiJournalRegistration",
                    "20261213210000_TaxiJournalReversal", "20261213220000_TaxiJournalReplacement"];
                if (builder.Configuration["RAILWAY_ENVIRONMENT_ID"] != "77a0b6e9-011c-45c5-8ece-41a4e8c7c2fe" ||
                    builder.Configuration["CashAccounting:AllowStagingTaxiJournalUpgrade"] != "true" ||
                    applied.Length != 54 || applied.LastOrDefault() != "20261213190000_TaxiPayoutReservations" ||
                    !pending.SequenceEqual(expectedJournal,StringComparer.Ordinal))
                    throw new InvalidOperationException("Taxi journal upgrade refused: environment or expected migration baseline differs.");
                // Operator must verify a fresh backup and quiescence first.
                await db.Database.MigrateAsync(expectedJournal[^1]);
                var appliedAfter = (await db.Database.GetAppliedMigrationsAsync()).OrderBy(id=>id,StringComparer.Ordinal).ToArray();
                if (!appliedAfter.SequenceEqual(known,StringComparer.Ordinal) || (await db.Database.GetPendingMigrationsAsync()).Any())
                    throw new InvalidOperationException("Taxi journal migration history verification failed.");
                // The upgrade must not manufacture accounting events, numbers or claims.
                var noNewTaxiHistory = await db.Database.SqlQueryRaw<bool>("""
                    SELECT (NOT EXISTS (SELECT 1 FROM "TaxiJournalSettlements")
                        AND NOT EXISTS (SELECT 1 FROM "TaxiJournalReversals")
                        AND NOT EXISTS (SELECT 1 FROM "TaxiJournalReplacements")
                        AND NOT EXISTS (SELECT 1 FROM "JournalRegistrationNumbers" WHERE "Kind" IN (3,4,5))) AS "Value"
                    """).SingleAsync();
                if (!noNewTaxiHistory) throw new InvalidOperationException("Unexpected taxi journal history after schema-only upgrade.");
                Console.WriteLine("TAXI_JOURNAL_STAGING_UPGRADE_COMPLETE applied=57 pending_after=0 new_taxi_history=0");
                return;
            }
            if (mode == Mode.StagingTaxiIncomeMigrate)
            {
                // Separate opt-in; the previously approved upgrade flag is not sufficient.
                string[] expectedTaxi = ["20261213180000_TaxiIncomeIdentities", "20261213190000_TaxiPayoutReservations"];
                if (builder.Configuration["RAILWAY_ENVIRONMENT_ID"] != "77a0b6e9-011c-45c5-8ece-41a4e8c7c2fe" ||
                    builder.Configuration["CashAccounting:AllowStagingTaxiIncomeUpgrade"] != "true" ||
                    applied.Length != 52 || applied.LastOrDefault() != "20261213150000_BankLedgerMappings" ||
                    !pending.SequenceEqual(expectedTaxi,StringComparer.Ordinal))
                    throw new InvalidOperationException("Taxi income upgrade refused: environment or expected migration baseline differs.");
                // Operator must verify a fresh backup and stop all writers first.
                await db.Database.MigrateAsync(expectedTaxi[^1]);
                var appliedAfter = (await db.Database.GetAppliedMigrationsAsync()).OrderBy(id=>id,StringComparer.Ordinal).ToArray();
                if (!appliedAfter.SequenceEqual(known,StringComparer.Ordinal) || (await db.Database.GetPendingMigrationsAsync()).Any())
                    throw new InvalidOperationException("Taxi income migration history verification failed.");
                Console.WriteLine("TAXI_INCOME_STAGING_UPGRADE_COMPLETE applied=54 pending_after=0");
                return;
            }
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
