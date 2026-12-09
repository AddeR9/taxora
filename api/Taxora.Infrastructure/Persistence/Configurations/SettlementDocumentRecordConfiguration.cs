using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class SettlementDocumentRecordConfiguration : IEntityTypeConfiguration<SettlementDocumentRecord>
{
    public void Configure(EntityTypeBuilder<SettlementDocumentRecord> entity)
    {
        entity.HasKey(x => new { x.OrganizationId, x.DocumentId, x.Revision });
        entity.Property(x => x.OrganizationId).ValueGeneratedNever();
        entity.Property(x => x.DocumentId).ValueGeneratedNever();
        entity.Property(x => x.Revision).ValueGeneratedNever();
        entity.Property(x => x.GrossAmount).HasColumnType("numeric");
        entity.HasAlternateKey(x => new { x.OrganizationId, x.DocumentId, x.Revision, x.Direction }).HasName("AK_SettlementDocuments_TenantRevisionDirection");
        entity.ToTable("SettlementDocuments", t =>
        {
            t.HasCheckConstraint("CK_SettlementDocuments_Amount", "\"GrossAmount\" > 0 AND \"GrossAmount\" <= 9999999999999999.99 AND \"GrossAmount\" = trunc(\"GrossAmount\", 2)");
            t.HasCheckConstraint("CK_SettlementDocuments_Direction", "\"Direction\" IN (0, 1)");
            t.HasCheckConstraint("CK_SettlementDocuments_Identity", "\"DocumentId\" <> '00000000-0000-0000-0000-000000000000' AND \"Revision\" <> '00000000-0000-0000-0000-000000000000'");
        });
        entity.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_SettlementDocuments_Organizations");
    }
}
