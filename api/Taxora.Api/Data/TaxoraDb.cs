using Microsoft.EntityFrameworkCore;

namespace Taxora.Api.Data;

public sealed class TaxoraDb(DbContextOptions<TaxoraDb> options) : DbContext(options)
{
    public DbSet<TaxoraUser> Users => Set<TaxoraUser>();
    public DbSet<EmailLoginCode> EmailLoginCodes => Set<EmailLoginCode>();
    public DbSet<AkarnetConnection> AkarnetConnections => Set<AkarnetConnection>();
    public DbSet<ReportingCenterConnection> ReportingCenterConnections => Set<ReportingCenterConnection>();
    public DbSet<MonthlyReport> MonthlyReports => Set<MonthlyReport>();
    public DbSet<ReportSyncJob> ReportSyncJobs => Set<ReportSyncJob>();
    public DbSet<ReportNotice> ReportNotices => Set<ReportNotice>();
    public DbSet<AccountingAgency> AccountingAgencies => Set<AccountingAgency>();
    public DbSet<AgencyMember> AgencyMembers => Set<AgencyMember>();
    public DbSet<AgencyClientLink> AgencyClientLinks => Set<AgencyClientLink>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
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
            entity.Property(x => x.PreferredReportingCenterId).HasMaxLength(48);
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
        });
        modelBuilder.Entity<ReportingCenterConnection>(entity =>
        {
            entity.HasKey(x => x.Id);
            // More than one provider per user; currently one account per provider.
            entity.HasIndex(x => new { x.UserId, x.ProviderId }).IsUnique();
            entity.HasIndex(x => new { x.ProviderId, x.ExternalAccountKey }).IsUnique();
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            entity.Property(x => x.ProviderId).HasMaxLength(48);
            entity.Property(x => x.Status).HasMaxLength(32);
            entity.Property(x => x.ExternalAccountKey).HasMaxLength(200);
            entity.Property(x => x.SessionSecretReference).HasMaxLength(300);
        });
        modelBuilder.Entity<MonthlyReport>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.UserId, x.Period, x.Source }).IsUnique();
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            entity.Property(x => x.Status).HasMaxLength(32);
            entity.Property(x => x.Source).HasMaxLength(32);
        });
        modelBuilder.Entity<ReportSyncJob>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.UserId, x.Source, x.Period }).IsUnique();
            entity.HasIndex(x => new { x.Status, x.UpdatedAt });
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            entity.Property(x => x.Source).HasMaxLength(32);
            entity.Property(x => x.Status).HasMaxLength(32);
            entity.Property(x => x.RequestSource).HasMaxLength(24);
            entity.Property(x => x.LastErrorCode).HasMaxLength(64);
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
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.CustomerUserId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<AccountingAgency>().WithMany().HasForeignKey(x => x.AgencyId).OnDelete(DeleteBehavior.Restrict);
            entity.Property(x => x.InvitedEmailNormalized).HasMaxLength(254);
            entity.Property(x => x.Status).HasMaxLength(32);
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
    // UI preference, NOT proof that this source is connected or legally authorized.
    public string? PreferredReportingCenterId { get; set; }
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
    public string? ExternalAccountKey { get; set; }
    public string Status { get; set; } = "pending_auth";
    // Referens till krypterad server-side lagring; aldrig cookies i databasen som klartext.
    public string? SessionSecretReference { get; set; }
    public long SessionVersion { get; set; } = 0;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastAuthenticatedAt { get; set; }
    public DateTimeOffset? LastExportedAt { get; set; }
}

// Generic future provider-connection model. The existing Åkarnet connection remains
// canonical for Åkarnet until its server-side auth + secrets are migrated safely.
public sealed class ReportingCenterConnection
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public required string ProviderId { get; set; }
    public string Status { get; set; } = "not_connected";
    public string? ExternalAccountKey { get; set; }
    public string? SessionSecretReference { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class MonthlyReport
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public DateOnly Period { get; set; }
    public string Source { get; set; } = "akarnet";
    public string Status { get; set; } = "pending_review";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

// A durable request for a period; original documents remain in MonthlyReports.
// The external connector may change Status only after checking the bound Åkarnet identity.
public sealed class ReportSyncJob
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public string Source { get; set; } = "akarnet";
    public DateOnly Period { get; set; }
    public string Status { get; set; } = "awaiting_connection";
    public string RequestSource { get; set; } = "manual";
    public DateTimeOffset RequestedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastAttemptAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public int AttemptCount { get; set; }
    public string? LastErrorCode { get; set; }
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
    public Guid CustomerUserId { get; set; }
    public Guid? AgencyId { get; set; }
    public string? InvitedEmailNormalized { get; set; }
    public string Status { get; set; } = "pending_agency";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ActivatedAt { get; set; }
}
