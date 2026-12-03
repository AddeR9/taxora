using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class AkarnetLoginGrantConfiguration : IEntityTypeConfiguration<AkarnetLoginGrant>
{
    public void Configure(EntityTypeBuilder<AkarnetLoginGrant> entity)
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
    }
}
