using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class BankSettlementSourceRecordConfiguration : IEntityTypeConfiguration<BankSettlementSourceRecord>
{
    public void Configure(EntityTypeBuilder<BankSettlementSourceRecord> entity)
    {
        entity.HasKey(x => new { x.OrganizationId, x.PaymentId });
        entity.Property(x => x.OrganizationId).ValueGeneratedNever();
        entity.Property(x => x.PaymentId).ValueGeneratedNever();
        entity.HasIndex(x => x.LinkId).IsUnique();
        entity.HasIndex(x => x.TransactionId).IsUnique();
        entity.HasIndex(x => new { x.OrganizationId, x.PaymentId, x.Direction }).HasDatabaseName("IX_BankSettlementSources_Payment");
        entity.ToTable("BankSettlementSources", t =>
        {
            t.HasCheckConstraint("CK_BankSettlementSources_Direction", "\"Direction\" = 0");
            t.HasCheckConstraint("CK_BankSettlementSources_Review", "\"ReviewVersion\" > 0");
        });
        entity.HasOne<PaymentRecord>().WithMany()
            .HasForeignKey(x => new { x.OrganizationId, x.PaymentId, x.Direction })
            .HasPrincipalKey(x => new { x.OrganizationId, x.Id, x.Direction })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_BankSettlementSources_Payments");
        entity.HasOne<BankDocumentLink>().WithMany().HasForeignKey(x => x.LinkId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_BankSettlementSources_Links");
        entity.HasOne<BankImportTransaction>().WithMany().HasForeignKey(x => x.TransactionId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_BankSettlementSources_Transactions");
    }
}
