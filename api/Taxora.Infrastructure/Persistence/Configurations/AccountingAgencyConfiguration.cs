using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class AccountingAgencyConfiguration : IEntityTypeConfiguration<AccountingAgency>
{
    public void Configure(EntityTypeBuilder<AccountingAgency> entity)
    {
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Name).HasMaxLength(160);
        entity.Property(x => x.OrganizationNumber).HasMaxLength(24);
        entity.Property(x => x.DirectoryStatus).HasMaxLength(32);
        entity.HasIndex(x => x.OrganizationNumber);
        entity.HasIndex(x => x.DirectoryStatus);
    }
}
