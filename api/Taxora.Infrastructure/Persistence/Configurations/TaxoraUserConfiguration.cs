using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class TaxoraUserConfiguration : IEntityTypeConfiguration<TaxoraUser>
{
    public void Configure(EntityTypeBuilder<TaxoraUser> entity)
    {
        entity.HasKey(x => x.Id);
        entity.HasIndex(x => x.NormalizedEmail).IsUnique();
        entity.HasIndex(x => x.GoogleSubject).IsUnique();
        entity.Property(x => x.Email).HasMaxLength(254);
        entity.Property(x => x.NormalizedEmail).HasMaxLength(254);
        entity.Property(x => x.GoogleSubject).HasMaxLength(255);
        entity.Property(x => x.FirstName).HasMaxLength(80);
        entity.Property(x => x.LastName).HasMaxLength(80);
        entity.Property(x => x.PhoneNumber).HasMaxLength(32);
        entity.Property(x => x.ProfileCompanyName).HasMaxLength(160);
        entity.Property(x => x.ProfileOrganizationNumber).HasMaxLength(24);
    }
}
