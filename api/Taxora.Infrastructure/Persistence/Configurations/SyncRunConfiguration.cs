using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class SyncRunConfiguration : IEntityTypeConfiguration<SyncRun>
{
    public void Configure(EntityTypeBuilder<SyncRun> entity)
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
    }
}
