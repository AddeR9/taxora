using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class SourceDocumentConfiguration : IEntityTypeConfiguration<SourceDocument>
{
    public void Configure(EntityTypeBuilder<SourceDocument> entity)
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
    }
}
