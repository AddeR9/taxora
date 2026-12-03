using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class AgencyNoticeConfiguration : IEntityTypeConfiguration<AgencyNotice>
{
    public void Configure(EntityTypeBuilder<AgencyNotice> entity)
    {
        entity.HasKey(x => x.Id);
        entity.HasIndex(x => new { x.UserId, x.LinkId, x.Kind, x.SourceId }).IsUnique();
        entity.HasIndex(x => new { x.UserId, x.GroupKey, x.ObservedAt });
        entity.HasIndex(x => x.CreatedAt);
        entity.HasIndex(x => x.ObservedAt).HasFilter("\"PushHandledAt\" IS NULL");
        entity.Property(x => x.Kind).HasMaxLength(24);
        entity.Property(x => x.GroupKey).HasMaxLength(128);
        entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        entity.HasOne<AgencyClientLink>().WithMany().HasForeignKey(x => x.LinkId).OnDelete(DeleteBehavior.Cascade);
    }
}
