using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class AkarnetConnectionConfiguration : IEntityTypeConfiguration<AkarnetConnection>
{
    public void Configure(EntityTypeBuilder<AkarnetConnection> entity)
    {
        entity.HasKey(x => x.Id);
        // MVP: exakt en Åkarnet-koppling per Taxora-användare.
        entity.HasIndex(x => x.UserId).IsUnique();
        // Tilldelas enbart efter verklig Åkarnet-inloggning av betrodd connector.
        // PostgreSQL tillåter flera NULL-värden i ett unikt index.
        entity.HasIndex(x => x.ExternalAccountKey).IsUnique();
        entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        entity.Property(x => x.ExternalAccountKey).HasMaxLength(200);
        entity.Property(x => x.SessionSecretReference).HasMaxLength(300);
        entity.Property(x => x.Status).HasMaxLength(32);
        entity.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(x => x.OrganizationId).IsUnique().HasFilter("\"OrganizationId\" IS NOT NULL");
    }
}
