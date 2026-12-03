using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class OrganizationSubscriptionConfiguration : IEntityTypeConfiguration<OrganizationSubscription>
{
    public void Configure(EntityTypeBuilder<OrganizationSubscription> entity)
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
    }
}
