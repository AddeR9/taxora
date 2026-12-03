using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class ProviderConnectionConfiguration : IEntityTypeConfiguration<ProviderConnection>
{
    public void Configure(EntityTypeBuilder<ProviderConnection> entity)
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
    }
}
