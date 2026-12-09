using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class ManualPaymentSourceRecordConfiguration : IEntityTypeConfiguration<ManualPaymentSourceRecord>
{
    public void Configure(EntityTypeBuilder<ManualPaymentSourceRecord> entity)
    {
        entity.HasKey(x => new { x.OrganizationId, x.PaymentId });
        entity.HasIndex(x => new { x.OrganizationId, x.DocumentId }).IsUnique();
        entity.HasIndex(x => new { x.OrganizationId, x.PaymentId, x.Direction }).HasDatabaseName("IX_ManualPaymentSources_Payment");
        entity.HasIndex(x => new { x.OrganizationId, x.DocumentId, x.DocumentRevision, x.Direction }).HasDatabaseName("IX_ManualPaymentSources_Document");
        entity.ToTable("ManualPaymentSources", t => t.HasCheckConstraint("CK_ManualPaymentSources_Direction", "\"Direction\" = 0"));
        entity.HasOne<PaymentRecord>().WithMany()
            .HasForeignKey(x => new { x.OrganizationId, x.PaymentId, x.Direction })
            .HasPrincipalKey(x => new { x.OrganizationId, x.Id, x.Direction })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_ManualPaymentSources_Payments");
        entity.HasOne<SettlementDocumentRecord>().WithMany()
            .HasForeignKey(x => new { x.OrganizationId, x.DocumentId, x.DocumentRevision, x.Direction })
            .HasPrincipalKey(x => new { x.OrganizationId, x.DocumentId, x.Revision, x.Direction })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_ManualPaymentSources_Documents");
    }
}
