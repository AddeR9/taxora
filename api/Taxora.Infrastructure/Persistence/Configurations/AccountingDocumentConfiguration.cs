using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class AccountingDocumentConfiguration : IEntityTypeConfiguration<AccountingDocument>
{
    public void Configure(EntityTypeBuilder<AccountingDocument> entity)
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
    }
}
