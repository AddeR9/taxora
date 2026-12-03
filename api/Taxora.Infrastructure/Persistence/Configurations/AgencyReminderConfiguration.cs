using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class AgencyReminderConfiguration : IEntityTypeConfiguration<AgencyReminder>
{
    public void Configure(EntityTypeBuilder<AgencyReminder> entity)
    {
        entity.HasKey(x => x.Id);
        entity.HasIndex(x => new { x.AgencyId, x.CustomerUserId, x.CreatedAt });
    }
}
