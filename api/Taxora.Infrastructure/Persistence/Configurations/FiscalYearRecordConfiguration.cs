using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class FiscalYearRecordConfiguration : IEntityTypeConfiguration<FiscalYearRecord>
{
    public void Configure(EntityTypeBuilder<FiscalYearRecord> entity)
    {
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.HasAlternateKey(x => new { x.OrganizationId, x.Id }).HasName("AK_FiscalYears_TenantId");
        entity.HasIndex(x => new { x.OrganizationId, x.Year }).IsUnique();
        entity.ToTable("FiscalYears", t =>
        {
            t.HasCheckConstraint("CK_FiscalYears_Year", "\"Year\" BETWEEN 1 AND 9999");
            t.HasCheckConstraint("CK_FiscalYears_Identity", "\"Id\" <> '00000000-0000-0000-0000-000000000000'");
        });
        entity.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_FiscalYears_Organizations");
    }
}
