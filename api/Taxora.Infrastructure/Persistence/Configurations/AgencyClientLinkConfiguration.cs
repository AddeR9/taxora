using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class AgencyClientLinkConfiguration : IEntityTypeConfiguration<AgencyClientLink>
{
    public void Configure(EntityTypeBuilder<AgencyClientLink> entity)
    {
        entity.HasKey(x => x.Id);
        // At most one pending or active accountant link for a customer.
        entity.HasIndex(x => x.CustomerUserId).IsUnique()
            .HasFilter("\"Status\" IN ('pending_agency', 'pending_email', 'active')");
        entity.HasIndex(x => new { x.AgencyId, x.Status });
        entity.HasIndex(x => new { x.InvitedEmailNormalized, x.Status });
        entity.HasIndex(x => x.InvitedCustomerEmailNormalized).IsUnique()
            .HasFilter("\"Status\" = 'pending_customer'");
        entity.Property(x => x.InvitedCustomerEmailNormalized).HasMaxLength(254);
        entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.CustomerUserId).OnDelete(DeleteBehavior.Cascade);
        entity.HasOne<AccountingAgency>().WithMany().HasForeignKey(x => x.AgencyId).OnDelete(DeleteBehavior.Restrict);
        entity.Property(x => x.InvitedEmailNormalized).HasMaxLength(254);
        entity.Property(x => x.Status).HasMaxLength(32);
        entity.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(x => x.OrganizationId).IsUnique()
            .HasFilter("\"OrganizationId\" IS NOT NULL AND \"Status\" IN ('pending_agency', 'pending_email', 'active')");
    }
}
