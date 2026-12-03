using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class BusinessLoanConfiguration : IEntityTypeConfiguration<BusinessLoan>
{
    public void Configure(EntityTypeBuilder<BusinessLoan> entity)
    {
        entity.HasKey(x => x.Id);
        entity.Property(x=>x.Label).HasMaxLength(100);
        entity.Property(x=>x.NormalizedLabel).HasMaxLength(100);
        entity.Property(x=>x.Lender).HasMaxLength(160);
        entity.Property(x=>x.ReferenceSuffix).HasMaxLength(4);
        entity.HasOne<BusinessVehicle>().WithMany().HasForeignKey(x=>x.VehicleId).OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(x=>new { x.OrganizationId,x.NormalizedLabel }).IsUnique();
        entity.HasOne<Organization>().WithMany().HasForeignKey(x=>x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x=>x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
