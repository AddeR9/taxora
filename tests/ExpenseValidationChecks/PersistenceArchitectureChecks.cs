using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Accounting;
using Taxora.Api.Data;

internal static class PersistenceArchitectureChecks
{
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("Failed: " + name);
    }

    public static void Run()
    {
        var assembly = typeof(TaxoraDb).Assembly;
        Check(assembly.GetName().Name == "Taxora.Infrastructure" &&
            typeof(AccountingDocument).Assembly == assembly &&
            typeof(BankDocumentLink).Assembly == assembly &&
            typeof(EfBankCostSource).Assembly == assembly,
            "persistence models and bank read adapter live in infrastructure");

        // Construct provider services only; GetMigrations reads assembly metadata,
        // never opens a database connection or applies migrations.
        var options = new DbContextOptionsBuilder<TaxoraDb>()
            .UseNpgsql("Host=localhost;Database=metadata_only;Username=unused;Password=unused")
            .Options;
        using var db = new TaxoraDb(options);
        var migrationsAssembly = db.GetService<IMigrationsAssembly>();
        var ids = db.Database.GetMigrations().ToArray();
        Check(migrationsAssembly.Assembly == assembly &&
            migrationsAssembly.ModelSnapshot?.GetType().Assembly == assembly,
            "EF discovers migrations and model snapshot in infrastructure by convention");
        // Every mapped entity has exactly one explicit configuration in Infrastructure.
        var configuredTypes = assembly.GetTypes()
            .SelectMany(type => type.GetInterfaces()
                .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEntityTypeConfiguration<>))
                .Select(i => i.GetGenericArguments()[0]))
            .ToArray();
        var mappedTypes = db.Model.GetEntityTypes().Select(e => e.ClrType).ToHashSet();
        Check(configuredTypes.Length == configuredTypes.Distinct().Count() &&
            mappedTypes.SetEquals(configuredTypes),
            "each mapped entity has exactly one configuration");
        Check(ids.Contains("20261213180000_TaxiIncomeIdentities",StringComparer.Ordinal) &&
            mappedTypes.Contains(typeof(TaxiIncomeIdentityRecord)), "taxi income identity migration discovered");
        Check(ids.Contains("20261213190000_TaxiPayoutReservations",StringComparer.Ordinal) &&
            mappedTypes.Contains(typeof(TaxiPayoutReservationRecord)), "taxi payout reservation migration discovered");
        Check(ids.Contains("20261213200000_TaxiJournalRegistration",StringComparer.Ordinal), "taxi journal migration discovered");
        Check(ids.Contains("20261213210000_TaxiJournalReversal",StringComparer.Ordinal), "taxi reversal migration discovered");
        Check(ids.Contains("20261213220000_TaxiJournalReplacement",StringComparer.Ordinal), "taxi replacement migration discovered");
        Check(ids.Contains("20261214150000_BankFormatIntake",StringComparer.Ordinal),"bank intake migration discovered");
        Check(ids.Contains("20261221100000_LearnedPlacement",StringComparer.Ordinal),"learned placement migration discovered");
        Check(ids.Contains("20261222090000_LearnedPlacementMatching",StringComparer.Ordinal),"learned placement matching migration discovered");
        Check(ids.Contains("20261222120000_LearnedPlacementCustomer",StringComparer.Ordinal),"learned placement customer migration discovered");
        Check(ids.Contains("20261224100000_LearnedPlacementRevocation",StringComparer.Ordinal),"learned placement revocation migration discovered");
        Check(ids.Contains("20261225100000_BankIntakeReturn",StringComparer.Ordinal),"bank intake return migration discovered");
        Check(ids.Contains("20261226100000_PlacementSuggestions",StringComparer.Ordinal),"placement suggestions migration discovered");
        Check(ids.Contains("20261227100000_DocumentVerifications",StringComparer.Ordinal),"document verifications migration discovered");
        Check(ids.Contains("20261228100000_PaymentConfirmedVerifications",StringComparer.Ordinal),"payment confirmation migration discovered");
        Check(ids.Contains("20261229100000_SalesReportVerifications",StringComparer.Ordinal),"sales report verification migration discovered");
        Check(!db.Database.HasPendingModelChanges(),
            "configuration extraction preserves the existing EF model snapshot");

        string[] historicalIds =
        [
            "20261119230000_AdoptExistingTaxoraSchema",
            "20261121190000_OrganizationBillingFoundation",
            "20261122110000_ConnectionSyncStatusFoundation",
            "20261122120000_AkarnetPortalBridgeDocuments",
            "20261122160000_RestoreProfileAndCenterCards",
            "20261122230000_AgencyCustomerInvitations",
            "20261123213000_AkarnetCloudLoginGrants",
            "20261124152000_AccountingDocumentStorage",
            "20261124170000_AccountingDocumentAnalysis",
            "20261124203000_AgencyDocumentReview",
            "20261124213000_AgencyReviewSnapshot",
            "20261124224500_AgencyPostingWorkspace",
            "20261124231500_PostingSuggestions",
            "20261124235000_AkarnetSalesPosting",
            "20261125220000_AddWebPush",
            "20261125230000_ScopeAgencyReminders",
            "20261126090000_AccountOnboarding",
            "20261126140000_AgencyNotifications",
            "20261127170000_AdminMfaEnrollment",
            "20261127180000_AdminDocumentCorrections",
            "20261128120000_IncomeStatementStorage",
            "20261129170000_BusinessLoanRegister",
            "20261129180000_BusinessVehicleRegister",
            "20261130130000_BankImportFoundation",
            "20261130150000_BankTransactionReview",
            "20261130180000_BankWorkbookOriginal",
            "20261130200000_BankAccountIdentity",
            "20261130213000_BankDocumentLinks",
            "20261130230000_BankAiSuggestions",
            "20261130233000_BankAiJobs",
            "20261130234500_BankAiDailyBudget",
        ];
        Check(historicalIds.All(id => ids.Contains(id, StringComparer.Ordinal)),
            "all 31 historical migration IDs remain discoverable");
        Check(ids.Contains("20261208110000_PaymentPersistenceFoundation", StringComparer.Ordinal), "payment persistence migration discovered");
        Check(mappedTypes.Contains(typeof(PaymentRecord)) && mappedTypes.Contains(typeof(SettlementDocumentRecord)) && mappedTypes.Contains(typeof(PaymentAllocationRecord)), "payment records mapped in infrastructure");
        Check(ids.Contains("20261208120000_AccountingEventPersistence", StringComparer.Ordinal) &&
            mappedTypes.Contains(typeof(AccountingEventRecord)), "accounting event persistence discovered");
        Check(ids.Contains("20261208130000_PostingAndFiscalPersistence", StringComparer.Ordinal) &&
            mappedTypes.Contains(typeof(FiscalYearRecord)) && mappedTypes.Contains(typeof(FiscalPeriodRecord)) &&
            mappedTypes.Contains(typeof(PostingRecord)) && mappedTypes.Contains(typeof(PostingLineRecord)),
            "posting and fiscal persistence discovered");
        Check(ids.Contains("20261208131000_VerifiedBankSettlementSource", StringComparer.Ordinal) &&
            mappedTypes.Contains(typeof(BankSettlementSourceRecord)), "verified bank settlement source discovered");
        Check(ids.Contains("20261212235000_JournalPersistenceFoundation", StringComparer.Ordinal) &&
            mappedTypes.Contains(typeof(JournalEntryRecord)) && mappedTypes.Contains(typeof(JournalEntryLineRecord)),
            "journal persistence migration and mappings discovered");
        Check(ids.Contains("20261213114000_JournalReversalPersistence", StringComparer.Ordinal) &&
            mappedTypes.Contains(typeof(JournalReversalRecord)) && mappedTypes.Contains(typeof(JournalReversalLineRecord)),
            "journal reversal persistence migration and mappings discovered");
        Check(ids.Contains("20261213120000_JournalReplacementPersistence", StringComparer.Ordinal) &&
            mappedTypes.Contains(typeof(JournalReplacementRecord)), "journal replacement migration discovered");
        Check(ids.Contains("20261213140000_OrganizationAccountingProfiles", StringComparer.Ordinal) &&
            mappedTypes.Contains(typeof(OrganizationAccountingProfileRecord)), "organization accounting profiles migration discovered");
        Check(ids.Contains("20261213150000_BankLedgerMappings",StringComparer.Ordinal) &&
            mappedTypes.Contains(typeof(BankLedgerMappingRecord)), "bank ledger mapping migration discovered");
        Check(!assembly.GetReferencedAssemblies().Any(a => a.Name == "Taxora.Api"),
            "infrastructure has no reverse dependency on API");
        Console.WriteLine("Persistence architecture and migration discovery checks passed.");
    }
}
