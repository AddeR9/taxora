using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class AccountingEventRecordConfiguration : IEntityTypeConfiguration<AccountingEventRecord>
{
    public void Configure(EntityTypeBuilder<AccountingEventRecord> entity)
    {
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.OrganizationId, x.Id }).HasName("AK_AccountingEvents_TenantId");
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Amount).HasColumnType("numeric");
        entity.HasIndex(x => new { x.OrganizationId, x.AllocationId }).IsUnique();
        entity.HasIndex(x => x.RegisteredBy);
        entity.ToTable("AccountingEvents", t =>
        {
            t.HasCheckConstraint("CK_AccountingEvents_Amount", "\"Amount\" > 0 AND \"Amount\" <= 9999999999999999.99 AND \"Amount\" = trunc(\"Amount\", 2)");
            t.HasCheckConstraint("CK_AccountingEvents_Direction", "\"Direction\" IN (0, 1)");
            t.HasCheckConstraint("CK_AccountingEvents_Date", "\"OccurredOn\" > DATE '0001-01-01'");
            t.HasCheckConstraint("CK_AccountingEvents_Audit", "\"RegisteredAt\" >= \"EvidenceConfirmedAt\"");
            t.HasCheckConstraint("CK_AccountingEvents_Identity", "\"Id\" <> '00000000-0000-0000-0000-000000000000' AND \"PaymentId\" <> '00000000-0000-0000-0000-000000000000' AND \"PaymentEvidenceId\" <> '00000000-0000-0000-0000-000000000000' AND \"DocumentId\" <> '00000000-0000-0000-0000-000000000000' AND \"DocumentRevision\" <> '00000000-0000-0000-0000-000000000000' AND \"EvidenceConfirmedBy\" <> '00000000-0000-0000-0000-000000000000' AND \"RegisteredBy\" <> '00000000-0000-0000-0000-000000000000'");
        });
        entity.HasOne<PaymentAllocationRecord>().WithMany()
            .HasForeignKey(x => new { x.OrganizationId, x.AllocationId })
            .HasPrincipalKey(x => new { x.OrganizationId, x.Id })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_AccountingEvents_Allocations");
        entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.RegisteredBy)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_AccountingEvents_RegisteredBy");
    }
}
