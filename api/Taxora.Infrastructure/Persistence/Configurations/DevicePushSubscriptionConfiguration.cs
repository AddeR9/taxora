using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class DevicePushSubscriptionConfiguration : IEntityTypeConfiguration<DevicePushSubscription>
{
    public void Configure(EntityTypeBuilder<DevicePushSubscription> entity)
    {
        entity.HasKey(x => x.Id);
        entity.HasIndex(x => x.EndpointHash).IsUnique();
        entity.HasIndex(x => x.UserId);
        entity.Property(x => x.EndpointHash).HasMaxLength(64);
        entity.Property(x => x.Endpoint).HasMaxLength(2048);
        entity.Property(x => x.P256dh).HasMaxLength(128);
        entity.Property(x => x.Auth).HasMaxLength(64);
        entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
