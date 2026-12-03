using Microsoft.EntityFrameworkCore;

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
    public DbSet<BankAiSuggestion> BankAiSuggestions => Set<BankAiSuggestion>();
    public DbSet<BankDocumentLink> BankDocumentLinks => Set<BankDocumentLink>();
    public DbSet<BankTransactionReview> BankTransactionReviews => Set<BankTransactionReview>();
    public DbSet<ManualExpenseDraft> ManualExpenseDrafts => Set<ManualExpenseDraft>();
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
        modelBuilder.Entity<BankAiSuggestion>(entity =>
        {
            entity.ToTable("BankAiSuggestions");
            entity.HasKey(x => x.TransactionId);
            entity.Property(x => x.TransactionId).ValueGeneratedNever();
            entity.Property(x => x.Queue).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Category).HasMaxLength(40);
            entity.Property(x => x.Model).HasMaxLength(128).IsRequired();
            entity.HasOne<BankImportTransaction>().WithMany().HasForeignKey(x => x.TransactionId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<BankDocumentLink>(entity =>
        {
            entity.HasKey(x=>x.Id);
            entity.HasIndex(x=>x.TransactionId).IsUnique().HasFilter("\"ReleasedAt\" IS NULL");
            entity.HasIndex(x=>x.DocumentId).IsUnique().HasFilter("\"ReleasedAt\" IS NULL");
            entity.HasIndex(x=>x.ConfirmedByUserId);
            entity.HasIndex(x=>x.ReleasedByUserId);
            entity.HasOne<BankImportTransaction>().WithMany().HasForeignKey(x=>x.TransactionId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AccountingDocument>().WithMany().HasForeignKey(x=>x.DocumentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x=>x.ConfirmedByUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x=>x.ReleasedByUserId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<BankTransactionReview>(entity =>
        {
            entity.HasKey(x=>x.Id);
            entity.Property(x=>x.Decision).HasMaxLength(16);
            entity.Property(x=>x.Category).HasMaxLength(40);
            entity.Property(x=>x.BusinessAmount).HasPrecision(18,2);
            entity.HasIndex(x=>new {x.TransactionId,x.Version}).IsUnique();
            entity.HasIndex(x=>x.ReviewedByUserId);
            entity.HasOne<BankImportTransaction>().WithMany().HasForeignKey(x=>x.TransactionId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x=>x.ReviewedByUserId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<ManualExpenseDraft>(entity =>
        {
            entity.HasKey(x=>x.Id);
            entity.Property(x=>x.Merchant).HasMaxLength(160);
            entity.Property(x=>x.Amount).HasPrecision(18,2);
            entity.Property(x=>x.Category).HasMaxLength(40);
            entity.Property(x=>x.Payment).HasMaxLength(16);
            entity.Property(x=>x.Note).HasMaxLength(500);
            entity.HasIndex(x=>new {x.OrganizationId,x.ExpenseDate});
            entity.HasIndex(x=>x.DocumentId);
            entity.HasIndex(x=>x.CreatedByUserId);
            entity.HasOne<Organization>().WithMany().HasForeignKey(x=>x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AccountingDocument>().WithMany().HasForeignKey(x=>x.DocumentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x=>x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<BankImportAccount>(entity =>
        {
            entity.HasKey(x=>x.Id);
            entity.Property(x=>x.Label).HasMaxLength(80);
            entity.Property(x=>x.NormalizedLabel).HasMaxLength(80);
            entity.Property(x=>x.Kind).HasMaxLength(16);
            entity.HasIndex(x=>new {x.OrganizationId,x.NormalizedLabel}).IsUnique();
            entity.Property(x=>x.BankIdentity).HasMaxLength(64);
            entity.HasIndex(x=>new {x.OrganizationId,x.BankIdentity}).IsUnique();
            entity.HasIndex(x=>x.CreatedByUserId);
            entity.HasOne<Organization>().WithMany().HasForeignKey(x=>x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x=>x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<BankImportBatch>(entity =>
        {
            entity.HasKey(x=>x.Id);
            entity.Property(x=>x.Fingerprint).HasMaxLength(64);
            entity.HasIndex(x=>new {x.AccountId,x.Fingerprint}).IsUnique();
            entity.HasIndex(x=>new {x.AccountId,x.PeriodStart,x.PeriodEnd});
            entity.HasIndex(x=>x.CreatedByUserId);
            entity.HasOne<BankImportAccount>().WithMany().HasForeignKey(x=>x.AccountId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x=>x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<BankImportTransaction>(entity =>
        {
            entity.HasKey(x=>x.Id);
            entity.Property(x=>x.Description).HasMaxLength(500);
            entity.Property(x=>x.Amount).HasPrecision(18,2);
            entity.HasIndex(x=>new {x.BatchId,x.RowNumber}).IsUnique();
            entity.HasOne<BankImportBatch>().WithMany().HasForeignKey(x=>x.BatchId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<BusinessVehicle>(entity =>
        {
            entity.HasKey(x=>x.Id);
            entity.Property(x=>x.Registration).HasMaxLength(6);
            entity.Property(x=>x.Model).HasMaxLength(60);
            entity.HasIndex(x=>new {x.OrganizationId,x.Registration}).IsUnique();
            entity.HasOne<Organization>().WithMany().HasForeignKey(x=>x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x=>x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<BusinessLoan>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x=>x.Label).HasMaxLength(100);
            entity.Property(x=>x.NormalizedLabel).HasMaxLength(100);
            entity.Property(x=>x.Lender).HasMaxLength(160);
            entity.Property(x=>x.ReferenceSuffix).HasMaxLength(4);
            entity.HasOne<BusinessVehicle>().WithMany().HasForeignKey(x=>x.VehicleId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(x=>new { x.OrganizationId,x.NormalizedLabel }).IsUnique();
            entity.HasOne<Organization>().WithMany().HasForeignKey(x=>x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x=>x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<AgencyNotice>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.UserId, x.LinkId, x.Kind, x.SourceId }).IsUnique();
            entity.HasIndex(x => new { x.UserId, x.GroupKey, x.ObservedAt });
            entity.HasIndex(x => x.CreatedAt);
            entity.HasIndex(x => x.ObservedAt).HasFilter("\"PushHandledAt\" IS NULL");
            entity.Property(x => x.Kind).HasMaxLength(24);
            entity.Property(x => x.GroupKey).HasMaxLength(128);
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<AgencyClientLink>().WithMany().HasForeignKey(x => x.LinkId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<AgencyNoticePreference>(entity =>
        {
            entity.HasKey(x => x.UserId);
            entity.Property(x => x.UserId).ValueGeneratedNever();
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<DevicePushSubscription>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.EndpointHash).IsUnique();
            entity.HasIndex(x => x.UserId);
            entity.Property(x => x.EndpointHash).HasMaxLength(64);
            entity.Property(x => x.Endpoint).HasMaxLength(2048);
            entity.Property(x => x.P256dh).HasMaxLength(128);
            entity.Property(x => x.Auth).HasMaxLength(64);
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<AgencyReminder>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.AgencyId, x.CustomerUserId, x.CreatedAt });
        });

        modelBuilder.Entity<TaxoraUser>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.NormalizedEmail).IsUnique();
            entity.HasIndex(x => x.GoogleSubject).IsUnique();
            entity.Property(x => x.Email).HasMaxLength(254);
            entity.Property(x => x.NormalizedEmail).HasMaxLength(254);
            entity.Property(x => x.GoogleSubject).HasMaxLength(255);
            entity.Property(x => x.FirstName).HasMaxLength(80);
            entity.Property(x => x.LastName).HasMaxLength(80);
            entity.Property(x => x.PhoneNumber).HasMaxLength(32);
            entity.Property(x => x.ProfileCompanyName).HasMaxLength(160);
            entity.Property(x => x.ProfileOrganizationNumber).HasMaxLength(24);
        });
        modelBuilder.Entity<EmailLoginCode>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.NormalizedEmail, x.CreatedAt });
            entity.Property(x => x.NormalizedEmail).HasMaxLength(254);
            entity.Property(x => x.CodeHash).HasMaxLength(64);
        });
        modelBuilder.Entity<AkarnetConnection>(entity =>
        {
            entity.HasKey(x => x.Id);
            // MVP: exakt en Åkarnet-koppling per Taxora-användare.
            entity.HasIndex(x => x.UserId).IsUnique();
            // Tilldelas enbart efter verklig Åkarnet-inloggning av betrodd connector.
            // PostgreSQL tillåter flera NULL-värden i ett unikt index.
            entity.HasIndex(x => x.ExternalAccountKey).IsUnique();
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            entity.Property(x => x.ExternalAccountKey).HasMaxLength(200);
            entity.Property(x => x.SessionSecretReference).HasMaxLength(300);
            entity.Property(x => x.Status).HasMaxLength(32);
            entity.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(x => x.OrganizationId).IsUnique().HasFilter("\"OrganizationId\" IS NOT NULL");
        });
        modelBuilder.Entity<MonthlyReport>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.UserId, x.Period, x.Source }).IsUnique();
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            entity.Property(x => x.Status).HasMaxLength(32);
            entity.Property(x => x.Source).HasMaxLength(32);
            entity.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(x => new { x.OrganizationId, x.Period, x.Source }).IsUnique()
                .HasFilter("\"OrganizationId\" IS NOT NULL");
        });
        modelBuilder.Entity<ReportNotice>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.UserId, x.CreatedAt });
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            entity.Property(x => x.Message).HasMaxLength(400);
        });
        modelBuilder.Entity<AccountingAgency>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(160);
            entity.Property(x => x.OrganizationNumber).HasMaxLength(24);
            entity.Property(x => x.DirectoryStatus).HasMaxLength(32);
            entity.HasIndex(x => x.OrganizationNumber);
            entity.HasIndex(x => x.DirectoryStatus);
        });
        modelBuilder.Entity<AgencyMember>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.AgencyId, x.UserId }).IsUnique();
            entity.HasOne<AccountingAgency>().WithMany().HasForeignKey(x => x.AgencyId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            entity.Property(x => x.Role).HasMaxLength(24);
        });
        modelBuilder.Entity<AgencyClientLink>(entity =>
        {
            entity.HasKey(x => x.Id);
            // At most one pending or active accountant link for a customer.
            entity.HasIndex(x => x.CustomerUserId).IsUnique()
                .HasFilter("\"Status\" IN ('pending_agency', 'pending_email', 'active')");
            entity.HasIndex(x => new { x.AgencyId, x.Status });
            entity.HasIndex(x => new { x.InvitedEmailNormalized, x.Status });
            entity.HasIndex(x => x.InvitedCustomerEmailNormalized).IsUnique()
                .HasFilter("\"Status\" = 'pending_customer'");
            entity.Property(x => x.InvitedCustomerEmailNormalized).HasMaxLength(254);
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.CustomerUserId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<AccountingAgency>().WithMany().HasForeignKey(x => x.AgencyId).OnDelete(DeleteBehavior.Restrict);
            entity.Property(x => x.InvitedEmailNormalized).HasMaxLength(254);
            entity.Property(x => x.Status).HasMaxLength(32);
            entity.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(x => x.OrganizationId).IsUnique()
                .HasFilter("\"OrganizationId\" IS NOT NULL AND \"Status\" IN ('pending_agency', 'pending_email', 'active')");
        });
        modelBuilder.Entity<Organization>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.DisplayName).HasMaxLength(160);
            entity.Property(x => x.SelectedReportingCenterId).HasMaxLength(48);
            entity.Property(x => x.OrganizationNumber).HasMaxLength(24);
            entity.Property(x => x.LegalForm).HasMaxLength(32);
            entity.Property(x => x.ProfileStatus).HasMaxLength(32);
            entity.HasIndex(x => x.OrganizationNumber);
        });
        modelBuilder.Entity<OrganizationMember>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Role).HasMaxLength(24);
            entity.HasIndex(x => new { x.OrganizationId, x.UserId }).IsUnique();
            entity.HasIndex(x => x.UserId);
            entity.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<ProviderConnection>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Provider).HasMaxLength(32);
            entity.Property(x => x.Status).HasMaxLength(32);
            entity.Property(x => x.IdentityType).HasMaxLength(64);
            entity.Property(x => x.ExternalIdentityFingerprint).HasMaxLength(64);
            entity.Property(x => x.SessionSecretReference).HasMaxLength(300);
            entity.HasIndex(x => new { x.OrganizationId, x.Provider }).IsUnique();
            entity.HasIndex(x => new { x.Provider, x.ExternalIdentityFingerprint }).IsUnique()
                .HasFilter("\"ExternalIdentityFingerprint\" IS NOT NULL");
            entity.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<OrganizationSubscription>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.PlanCode).HasMaxLength(64);
            entity.Property(x => x.Status).HasMaxLength(32);
            entity.Property(x => x.BillingInterval).HasMaxLength(16);
            entity.Property(x => x.BillingProvider).HasMaxLength(32);
            entity.Property(x => x.ProviderCustomerReference).HasMaxLength(200);
            entity.Property(x => x.ProviderSubscriptionReference).HasMaxLength(200);
            entity.HasIndex(x => x.OrganizationId).IsUnique();
            entity.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<AccountingDocument>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.FileName).HasMaxLength(300);
            entity.Property(x => x.ContentType).HasMaxLength(100);
            entity.Property(x => x.ObjectKey).HasMaxLength(400);
            entity.Property(x => x.Sha256).HasMaxLength(64);
            entity.Property(x => x.Kind).HasMaxLength(16);
            entity.Property(x => x.Status).HasMaxLength(32);
            entity.Property(x => x.AnalysisState).HasMaxLength(24);
            entity.Property(x => x.Supplier).HasMaxLength(250);
            entity.Property(x => x.Currency).HasMaxLength(3);
            entity.Property(x => x.GrossAmount).HasPrecision(18, 2);
            entity.Property(x => x.VatAmount).HasPrecision(18, 2);
            entity.Property(x => x.AnalysisModel).HasMaxLength(80);
            entity.HasIndex(x => new { x.AnalysisState, x.CreatedAt });
            entity.HasIndex(x => new { x.OrganizationId, x.Sha256 }).IsUnique();
            entity.HasIndex(x => new { x.OrganizationId, x.Period });
            entity.HasIndex(x => x.ObjectKey).IsUnique();
            entity.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.UploadedByUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.ReviewedByUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AccountingAgency>().WithMany().HasForeignKey(x => x.ReviewedByAgencyId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.ExcludedByUserId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<SourceDocument>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.FileName).HasMaxLength(300);
            entity.Property(x => x.LocalStorageKey).HasMaxLength(400);
            entity.Property(x => x.Sha256).HasMaxLength(64);
            entity.Property(x => x.ValidationStatus).HasMaxLength(32);
            entity.HasIndex(x => x.SyncRunId).IsUnique();
            entity.HasIndex(x => new { x.OrganizationId, x.MonthlyReportId });
            entity.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<SyncRun>().WithMany().HasForeignKey(x => x.SyncRunId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<MonthlyReport>().WithMany().HasForeignKey(x => x.MonthlyReportId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<SyncRun>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Provider).HasMaxLength(32);
            entity.Property(x => x.Trigger).HasMaxLength(32);
            entity.Property(x => x.State).HasMaxLength(32);
            entity.Property(x => x.FailureCode).HasMaxLength(64);
            entity.HasIndex(x => new { x.OrganizationId, x.UpdatedAt });
            // Never run concurrent collection jobs for the same company/provider/month.
            entity.HasIndex(x => new { x.OrganizationId, x.Provider, x.Period }).IsUnique()
                .HasFilter("\"State\" IN ('queued', 'awaiting_login', 'fetching', 'validating')");
            entity.HasOne<Organization>().WithMany()
                .HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.ToTable(t => t.HasCheckConstraint("CK_SyncRuns_State",
                "\"State\" IN ('queued', 'awaiting_login', 'fetching', 'validating', 'completed', 'completed_empty', 'failed')"));
        });
        modelBuilder.Entity<AkarnetLoginGrant>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.OrganizationId, x.Status });
            entity.HasIndex(x => x.ExpiresAt);
            entity.ToTable(t => t.HasCheckConstraint("CK_AkarnetLoginGrants_Status",
                "\"Status\" IN ('pending', 'consumed', 'revoked')"));
            entity.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(16).IsRequired();
            entity.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<SubscriptionChange>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.PreviousPlanCode).HasMaxLength(64);
            entity.Property(x => x.NewPlanCode).HasMaxLength(64);
            entity.Property(x => x.Reason).HasMaxLength(64);
            entity.HasIndex(x => new { x.SubscriptionId, x.ChangedAt });
            entity.HasOne<OrganizationSubscription>().WithMany().HasForeignKey(x => x.SubscriptionId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.ChangedByUserId).OnDelete(DeleteBehavior.SetNull);
        });
    }
}

public sealed class TaxoraUser
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Email { get; set; }
    public required string NormalizedEmail { get; set; }
    public string? GoogleSubject { get; set; }
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public string? PhoneNumber { get; set; }
    public string? ProfileCompanyName { get; set; }
    public string? ProfileOrganizationNumber { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class EmailLoginCode
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string NormalizedEmail { get; set; }
    public required string CodeHash { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAt { get; set; }
    public bool Consumed { get; set; }
    public int FailedAttempts { get; set; }
}

// En Taxora-inloggning => en koppling. Extern identifierare får bara skrivas av serverns
// betrodda Åkarnet-connector efter verifierad inloggning (aldrig från React eller POST-body).
public sealed class AkarnetConnection
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    // V5 transitional owner. Legacy UserId remains until all APIs use organization authorization.
    public Guid? OrganizationId { get; set; }
    public string? ExternalAccountKey { get; set; }
    public string Status { get; set; } = "pending_auth";
    // Referens till krypterad server-side lagring; aldrig cookies i databasen som klartext.
    public string? SessionSecretReference { get; set; }
    public long SessionVersion { get; set; } = 0;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastAuthenticatedAt { get; set; }
    public DateTimeOffset? LastExportedAt { get; set; }
}

public sealed class MonthlyReport
{
    public string? SalesPostingJson { get; set; }
    public string? SalesPostingHistoryJson { get; set; }
    public Guid? SalesPostingRevision { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public Guid? OrganizationId { get; set; }
    public DateOnly Period { get; set; }
    public string Source { get; set; } = "akarnet";
    public string Status { get; set; } = "pending_review";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class ReportNotice
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public required string Message { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ReadAt { get; set; }
}

// An accounting agency is not publicly discoverable until explicitly approved.
public sealed class AccountingAgency
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Name { get; set; }
    public required string OrganizationNumber { get; set; }
    public string DirectoryStatus { get; set; } = "pending_review";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class AgencyMember
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AgencyId { get; set; }
    public Guid UserId { get; set; }
    public string Role { get; set; } = "owner";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class AgencyClientLink
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? CustomerUserId { get; set; }
    public Guid? OrganizationId { get; set; }
    public Guid? AgencyId { get; set; }
    public string? InvitedEmailNormalized { get; set; }
    // Email requested by the accounting firm. This does not grant document access.
    public string? InvitedCustomerEmailNormalized { get; set; }
    public string Status { get; set; } = "pending_agency";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ActivatedAt { get; set; }
}

// OAuth-style one-time authorization for a future private Åkarnet browser broker.
// This table NEVER stores passwords, cookies, or plaintext bearer grants.
public sealed class AkarnetLoginGrant
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public Guid UserId { get; set; }
    public required string TokenHash { get; set; }
    public string Status { get; set; } = "pending";
    public DateTimeOffset IssuedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }
}

public sealed class AgencyNotice
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public Guid LinkId { get; set; }
    public Guid SourceId { get; set; }
    public required string Kind { get; set; }
    public required string GroupKey { get; set; }
    public DateOnly? Period { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ObservedAt { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
    public DateTimeOffset? PushHandledAt { get; set; }
}

public sealed class AgencyNoticePreference
{
    public Guid UserId { get; set; }
    public bool Requests { get; set; } = true;
    public bool Reports { get; set; } = true;
    public bool Documents { get; set; }
}
