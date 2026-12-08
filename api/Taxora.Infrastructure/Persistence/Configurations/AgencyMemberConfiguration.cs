using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class AgencyMemberConfiguration : IEntityTypeConfiguration<AgencyMember>
{
    public void Configure(EntityTypeBuilder<AgencyMember> entity)
    {
        entity.HasKey(x => x.Id);
        entity.HasIndex(x => new { x.AgencyId, x.UserId }).IsUnique();
        entity.HasOne<AccountingAgency>().WithMany().HasForeignKey(x => x.AgencyId).OnDelete(DeleteBehavior.Cascade);
        entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        entity.Property(x => x.Role).HasMaxLength(24);
    }
}
