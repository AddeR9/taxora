using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class OrganizationConfiguration : IEntityTypeConfiguration<Organization>
{
    public void Configure(EntityTypeBuilder<Organization> entity)
    {
        entity.HasKey(x => x.Id);
        entity.Property(x => x.DisplayName).HasMaxLength(160);
        entity.Property(x => x.SelectedReportingCenterId).HasMaxLength(48);
        entity.Property(x => x.OrganizationNumber).HasMaxLength(24);
        entity.Property(x => x.LegalForm).HasMaxLength(32);
        entity.Property(x => x.ProfileStatus).HasMaxLength(32);
        entity.HasIndex(x => x.OrganizationNumber);
    }
}
