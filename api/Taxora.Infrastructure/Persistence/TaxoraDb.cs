using Microsoft.EntityFrameworkCore;
using Taxora.Infrastructure.Persistence.Configurations;

namespace Taxora.Api.Data;

public sealed class TaxoraDb(DbContextOptions<TaxoraDb> options) : DbContext(options)
{
    public DbSet<TaxoraUser> Users => Set<TaxoraUser>();
    public DbSet<EmailLoginCode> EmailLoginCodes => Set<EmailLoginCode>();
    public DbSet<AkarnetConnection> AkarnetConnections => Set<AkarnetConnection>();
    public DbSet<MonthlyReport> MonthlyReports => Set<MonthlyReport>();
    public DbSet<ReportNotice> ReportNotices => Set<ReportNotice>();
    public DbSet<AccountingAgency> AccountingAgencies => Set<AccountingAgency>();
    public DbSet<AgencyMember> AgencyMembers => Set<AgencyMember>();
    public DbSet<AgencyClientLink> AgencyClientLinks => Set<AgencyClientLink>();
    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<OrganizationMember> OrganizationMembers => Set<OrganizationMember>();
    public DbSet<ProviderConnection> ProviderConnections => Set<ProviderConnection>();
    public DbSet<OrganizationSubscription> OrganizationSubscriptions => Set<OrganizationSubscription>();
    public DbSet<SubscriptionChange> SubscriptionChanges => Set<SubscriptionChange>();
    public DbSet<SyncRun> SyncRuns => Set<SyncRun>();
    public DbSet<BankSettlementSourceRecord> BankSettlementSources => Set<BankSettlementSourceRecord>();
    public DbSet<ManualPaymentSourceRecord> ManualPaymentSources => Set<ManualPaymentSourceRecord>();
    public DbSet<OrganizationAccountingProfileRecord> OrganizationAccountingProfiles => Set<OrganizationAccountingProfileRecord>();
    public DbSet<FiscalYearRecord> FiscalYears => Set<FiscalYearRecord>();
    public DbSet<FiscalPeriodRecord> FiscalPeriods => Set<FiscalPeriodRecord>();
    public DbSet<LockedPaymentCorrectionRecord> LockedPaymentCorrections => Set<LockedPaymentCorrectionRecord>();
    public DbSet<JournalReplacementRecord> JournalReplacements => Set<JournalReplacementRecord>();
    public DbSet<JournalReversalRecord> JournalReversals => Set<JournalReversalRecord>();
    public DbSet<JournalReversalLineRecord> JournalReversalLines => Set<JournalReversalLineRecord>();
    public DbSet<JournalEntryRecord> JournalEntries => Set<JournalEntryRecord>();
    public DbSet<JournalEntryLineRecord> JournalEntryLines => Set<JournalEntryLineRecord>();
    public DbSet<PostingRecord> PostingProposals => Set<PostingRecord>();
    public DbSet<PostingLineRecord> PostingProposalLines => Set<PostingLineRecord>();
    public DbSet<AccountingEventRecord> AccountingEvents => Set<AccountingEventRecord>();
    public DbSet<TaxiIncomeIdentityRecord> TaxiIncomeIdentities => Set<TaxiIncomeIdentityRecord>();
    public DbSet<TaxiPayoutReservationRecord> TaxiPayoutReservations => Set<TaxiPayoutReservationRecord>();
    public DbSet<PaymentRecord> Payments => Set<PaymentRecord>();
    public DbSet<SettlementDocumentRecord> SettlementDocuments => Set<SettlementDocumentRecord>();
    public DbSet<PaymentAllocationRecord> PaymentAllocations => Set<PaymentAllocationRecord>();
    public DbSet<BankAiSuggestion> BankAiSuggestions => Set<BankAiSuggestion>();
    public DbSet<BankDocumentLink> BankDocumentLinks => Set<BankDocumentLink>();
    public DbSet<BankTransactionReview> BankTransactionReviews => Set<BankTransactionReview>();
    public DbSet<ManualExpenseDraft> ManualExpenseDrafts => Set<ManualExpenseDraft>();
    public DbSet<BankLedgerMappingRecord> BankLedgerMappings => Set<BankLedgerMappingRecord>();
    public DbSet<BankImportAccount> BankImportAccounts => Set<BankImportAccount>();
    public DbSet<BankImportBatch> BankImportBatches => Set<BankImportBatch>();
    public DbSet<BankImportTransaction> BankImportTransactions => Set<BankImportTransaction>();
    public DbSet<BusinessVehicle> BusinessVehicles => Set<BusinessVehicle>();
    public DbSet<BusinessLoan> BusinessLoans => Set<BusinessLoan>();
    public DbSet<AccountingDocument> AccountingDocuments => Set<AccountingDocument>();
    public DbSet<SourceDocument> SourceDocuments => Set<SourceDocument>();
    public DbSet<AkarnetLoginGrant> AkarnetLoginGrants => Set<AkarnetLoginGrant>();

    public DbSet<DevicePushSubscription> DevicePushSubscriptions => Set<DevicePushSubscription>();
    public DbSet<AgencyReminder> AgencyReminders => Set<AgencyReminder>();
    public DbSet<AgencyNotice> AgencyNotices => Set<AgencyNotice>();
    public DbSet<AgencyNoticePreference> AgencyNoticePreferences => Set<AgencyNoticePreference>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Explicit registration preserves the original EF model-building order.
        modelBuilder.ApplyConfiguration(new BankAiSuggestionConfiguration());
        modelBuilder.ApplyConfiguration(new BankDocumentLinkConfiguration());
        modelBuilder.ApplyConfiguration(new BankTransactionReviewConfiguration());
        modelBuilder.ApplyConfiguration(new ManualExpenseDraftConfiguration());
        modelBuilder.ApplyConfiguration(new BankImportAccountConfiguration());
        modelBuilder.ApplyConfiguration(new BankLedgerMappingRecordConfiguration());
        modelBuilder.ApplyConfiguration(new BankImportBatchConfiguration());
        modelBuilder.ApplyConfiguration(new BankImportTransactionConfiguration());
        modelBuilder.ApplyConfiguration(new BusinessVehicleConfiguration());
        modelBuilder.ApplyConfiguration(new BusinessLoanConfiguration());
        modelBuilder.ApplyConfiguration(new AgencyNoticeConfiguration());
        modelBuilder.ApplyConfiguration(new AgencyNoticePreferenceConfiguration());
        modelBuilder.ApplyConfiguration(new DevicePushSubscriptionConfiguration());
        modelBuilder.ApplyConfiguration(new AgencyReminderConfiguration());
        modelBuilder.ApplyConfiguration(new TaxoraUserConfiguration());
        modelBuilder.ApplyConfiguration(new EmailLoginCodeConfiguration());
        modelBuilder.ApplyConfiguration(new AkarnetConnectionConfiguration());
        modelBuilder.ApplyConfiguration(new MonthlyReportConfiguration());
        modelBuilder.ApplyConfiguration(new ReportNoticeConfiguration());
        modelBuilder.ApplyConfiguration(new AccountingAgencyConfiguration());
        modelBuilder.ApplyConfiguration(new AgencyMemberConfiguration());
        modelBuilder.ApplyConfiguration(new AgencyClientLinkConfiguration());
        modelBuilder.ApplyConfiguration(new OrganizationConfiguration());
        modelBuilder.ApplyConfiguration(new OrganizationMemberConfiguration());
        modelBuilder.ApplyConfiguration(new ProviderConnectionConfiguration());
        modelBuilder.ApplyConfiguration(new OrganizationSubscriptionConfiguration());
        modelBuilder.ApplyConfiguration(new AccountingDocumentConfiguration());
        modelBuilder.ApplyConfiguration(new SourceDocumentConfiguration());
        modelBuilder.ApplyConfiguration(new SyncRunConfiguration());
        modelBuilder.ApplyConfiguration(new AkarnetLoginGrantConfiguration());
        modelBuilder.ApplyConfiguration(new PaymentRecordConfiguration());
        modelBuilder.ApplyConfiguration(new SettlementDocumentRecordConfiguration());
        modelBuilder.ApplyConfiguration(new PaymentAllocationRecordConfiguration());
        modelBuilder.ApplyConfiguration(new AccountingEventRecordConfiguration());
        modelBuilder.ApplyConfiguration(new TaxiIncomeIdentityRecordConfiguration());
        modelBuilder.ApplyConfiguration(new TaxiPayoutReservationRecordConfiguration());
        modelBuilder.ApplyConfiguration(new BankSettlementSourceRecordConfiguration());
        modelBuilder.ApplyConfiguration(new ManualPaymentSourceRecordConfiguration());
        modelBuilder.ApplyConfiguration(new FiscalYearRecordConfiguration());
        modelBuilder.ApplyConfiguration(new OrganizationAccountingProfileRecordConfiguration());
        modelBuilder.ApplyConfiguration(new FiscalPeriodRecordConfiguration());
        modelBuilder.ApplyConfiguration(new PostingRecordConfiguration());
        modelBuilder.ApplyConfiguration(new JournalEntryRecordConfiguration());
        modelBuilder.ApplyConfiguration(new JournalReversalRecordConfiguration());
        modelBuilder.ApplyConfiguration(new JournalReplacementRecordConfiguration());
        modelBuilder.ApplyConfiguration(new JournalReversalLineRecordConfiguration());
        modelBuilder.ApplyConfiguration(new JournalEntryLineRecordConfiguration());
        modelBuilder.ApplyConfiguration(new LockedPaymentCorrectionRecordConfiguration());
        modelBuilder.ApplyConfiguration(new PostingLineRecordConfiguration());
        modelBuilder.ApplyConfiguration(new SubscriptionChangeConfiguration());
    }
}
