using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

// Baseline snapshot of the v4 model after adopting existing Taxora databases.
// Future 'dotnet ef migrations add' operations compare against this model.
[DbContext(typeof(TaxoraDb))]
public sealed class TaxoraDbModelSnapshot : ModelSnapshot
{
    protected override void BuildModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasAnnotation("ProductVersion", "10.0.3");

        modelBuilder.Entity<TaxoraUser>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.NormalizedEmail).IsUnique();
            entity.HasIndex(x => x.GoogleSubject).IsUnique();
            entity.Property(x => x.Email).HasMaxLength(254);
            entity.Property(x => x.NormalizedEmail).HasMaxLength(254);
            entity.Property(x => x.GoogleSubject).HasMaxLength(255);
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
            entity.HasIndex(x => x.UserId).IsUnique();
            entity.HasIndex(x => x.ExternalAccountKey).IsUnique();
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.Property(x => x.ExternalAccountKey).HasMaxLength(200);
            entity.Property(x => x.SessionSecretReference).HasMaxLength(300);
            entity.Property(x => x.Status).HasMaxLength(32);
        });
        modelBuilder.Entity<MonthlyReport>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.UserId, x.Period, x.Source }).IsUnique();
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.Property(x => x.Status).HasMaxLength(32);
            entity.Property(x => x.Source).HasMaxLength(32);
        });
        modelBuilder.Entity<ReportNotice>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.UserId, x.CreatedAt });
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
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
            entity.HasOne<AccountingAgency>().WithMany().HasForeignKey(x => x.AgencyId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.Property(x => x.Role).HasMaxLength(24);
        });
        modelBuilder.Entity<AgencyClientLink>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.CustomerUserId).IsUnique()
                .HasFilter("\"Status\" IN ('pending_agency', 'pending_email', 'active')");
            entity.HasIndex(x => new { x.AgencyId, x.Status });
            entity.HasIndex(x => new { x.InvitedEmailNormalized, x.Status });
            entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.CustomerUserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<AccountingAgency>().WithMany().HasForeignKey(x => x.AgencyId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.Property(x => x.InvitedEmailNormalized).HasMaxLength(254);
            entity.Property(x => x.Status).HasMaxLength(32);
        });
    }
}
