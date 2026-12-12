using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class LockedPaymentCorrectionRecordConfiguration : IEntityTypeConfiguration<LockedPaymentCorrectionRecord>
{
    public void Configure(EntityTypeBuilder<LockedPaymentCorrectionRecord> entity)
    {
        entity.HasKey(x=>x.Id);
        entity.Property(x=>x.Id).ValueGeneratedNever();
        entity.Property(x=>x.ReplacementAmount).HasColumnType("numeric");
        entity.HasIndex(x=>new {x.OrganizationId,x.EventId}).IsUnique().HasFilter("\"WithdrawnAt\" IS NULL");
        entity.HasIndex(x=>x.RequestedBy);
        entity.HasIndex(x=>x.WithdrawnBy);
        entity.HasOne<AccountingEventRecord>().WithMany().HasForeignKey(x=>new {x.OrganizationId,x.EventId})
            .HasPrincipalKey(x=>new {x.OrganizationId,x.Id}).OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_LockedPaymentCorrections_Events");
        entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x=>x.RequestedBy).OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_LockedPaymentCorrections_RequestedBy");
        entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x=>x.WithdrawnBy).OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_LockedPaymentCorrections_WithdrawnBy");
        entity.ToTable("LockedPaymentCorrections", t=>t.HasCheckConstraint("CK_LockedPaymentCorrections_Withdrawal", "(\"WithdrawnAt\" IS NULL AND \"WithdrawnBy\" IS NULL) OR (\"WithdrawnAt\" IS NOT NULL AND \"WithdrawnBy\" IS NOT NULL AND \"WithdrawnAt\" >= \"RequestedAt\")"));
        entity.ToTable("LockedPaymentCorrections", t=>t.HasCheckConstraint("CK_LockedPaymentCorrections_Replacement", "(\"ReplacementPaymentDate\" IS NULL AND \"ReplacementAmount\" IS NULL) OR (\"ReplacementPaymentDate\" IS NOT NULL AND \"ReplacementPaymentDate\" > DATE '0001-01-01' AND \"ReplacementAmount\" IS NOT NULL AND \"ReplacementAmount\" > 0 AND \"ReplacementAmount\" <= 9999999999999999.99 AND \"ReplacementAmount\" = trunc(\"ReplacementAmount\", 2))"));
    }
}
