using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class SubscriptionChangeConfiguration : IEntityTypeConfiguration<SubscriptionChange>
{
    public void Configure(EntityTypeBuilder<SubscriptionChange> entity)
    {
        entity.HasKey(x => x.Id);
        entity.Property(x => x.PreviousPlanCode).HasMaxLength(64);
        entity.Property(x => x.NewPlanCode).HasMaxLength(64);
        entity.Property(x => x.Reason).HasMaxLength(64);
        entity.HasIndex(x => new { x.SubscriptionId, x.ChangedAt });
        entity.HasOne<OrganizationSubscription>().WithMany().HasForeignKey(x => x.SubscriptionId).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.ChangedByUserId).OnDelete(DeleteBehavior.SetNull);
    }
}
