using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class PaymentAllocationRecordConfiguration : IEntityTypeConfiguration<PaymentAllocationRecord>
{
    public void Configure(EntityTypeBuilder<PaymentAllocationRecord> entity)
    {
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.OrganizationId, x.Id }).HasName("AK_PaymentAllocations_TenantId");
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Amount).HasColumnType("numeric");
        entity.HasIndex(x => new { x.OrganizationId, x.PaymentId, x.Direction }).HasDatabaseName("IX_PaymentAllocations_Payment");
        entity.HasIndex(x => new { x.OrganizationId, x.DocumentId, x.DocumentRevision, x.Direction }).HasDatabaseName("IX_PaymentAllocations_Document");
        entity.HasIndex(x => x.ConfirmedBy);
        entity.HasIndex(x => x.ReleasedBy);
        entity.ToTable("PaymentAllocations", t =>
        {
            t.HasCheckConstraint("CK_PaymentAllocations_Amount", "\"Amount\" > 0 AND \"Amount\" <= 9999999999999999.99 AND \"Amount\" = trunc(\"Amount\", 2)");
            t.HasCheckConstraint("CK_PaymentAllocations_Identity", "\"Id\" <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("CK_PaymentAllocations_Release", "(\"ReleasedBy\" IS NULL AND \"ReleasedAt\" IS NULL) OR (\"ReleasedBy\" IS NOT NULL AND \"ReleasedAt\" IS NOT NULL AND \"ReleasedAt\" >= \"ConfirmedAt\")");
        });
        entity.HasOne<PaymentRecord>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.PaymentId, x.Direction }).HasPrincipalKey(x => new { x.OrganizationId, x.Id, x.Direction }).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_PaymentAllocations_Payments");
        entity.HasOne<SettlementDocumentRecord>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.DocumentId, x.DocumentRevision, x.Direction }).HasPrincipalKey(x => new { x.OrganizationId, x.DocumentId, x.Revision, x.Direction }).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_PaymentAllocations_SettlementDocuments");
        entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.ConfirmedBy).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_PaymentAllocations_ConfirmedBy");
        entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.ReleasedBy).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_PaymentAllocations_ReleasedBy");
    }
}
