using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class AgencyNoticePreferenceConfiguration : IEntityTypeConfiguration<AgencyNoticePreference>
{
    public void Configure(EntityTypeBuilder<AgencyNoticePreference> entity)
    {
        entity.HasKey(x => x.UserId);
        entity.Property(x => x.UserId).ValueGeneratedNever();
        entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
