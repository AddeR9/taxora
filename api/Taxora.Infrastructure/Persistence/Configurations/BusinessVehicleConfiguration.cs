using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class BusinessVehicleConfiguration : IEntityTypeConfiguration<BusinessVehicle>
{
    public void Configure(EntityTypeBuilder<BusinessVehicle> entity)
    {
        entity.HasKey(x=>x.Id);
        entity.Property(x=>x.Registration).HasMaxLength(6);
        entity.Property(x=>x.Model).HasMaxLength(60);
        entity.HasIndex(x=>new {x.OrganizationId,x.Registration}).IsUnique();
        entity.HasOne<Organization>().WithMany().HasForeignKey(x=>x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x=>x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
