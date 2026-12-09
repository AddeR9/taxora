using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class PaymentRecordConfiguration : IEntityTypeConfiguration<PaymentRecord>
{
    public void Configure(EntityTypeBuilder<PaymentRecord> entity)
    {
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Amount).HasColumnType("numeric");
        entity.HasAlternateKey(x => new { x.OrganizationId, x.Id, x.Direction }).HasName("AK_Payments_TenantIdDirection");
        entity.HasIndex(x => new { x.OrganizationId, x.EvidenceId }).IsUnique();
        entity.ToTable("Payments", t =>
        {
            t.HasCheckConstraint("CK_Payments_Amount", "\"Amount\" > 0 AND \"Amount\" <= 9999999999999999.99 AND \"Amount\" = trunc(\"Amount\", 2)");
            t.HasCheckConstraint("CK_Payments_Direction", "\"Direction\" IN (0, 1)");
            t.HasCheckConstraint("CK_Payments_Identity", "\"Id\" <> '00000000-0000-0000-0000-000000000000' AND \"EvidenceId\" <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("CK_Payments_Date", "\"PaymentDate\" > DATE '0001-01-01'");
        });
        entity.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_Payments_Organizations");
    }
}
