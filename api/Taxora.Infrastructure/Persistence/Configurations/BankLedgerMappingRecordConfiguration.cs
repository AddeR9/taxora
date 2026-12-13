using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class BankLedgerMappingRecordConfiguration : IEntityTypeConfiguration<BankLedgerMappingRecord>
{
    public void Configure(EntityTypeBuilder<BankLedgerMappingRecord> entity)
    {
        entity.HasKey(x=>x.Id);
        entity.Property(x=>x.Id).ValueGeneratedNever();
        entity.Property(x=>x.LedgerAccount).HasMaxLength(4);
        entity.HasIndex(x=>new {x.OrganizationId,x.BankAccountId}).IsUnique().HasDatabaseName("IX_BankLedgerMappings_Bank");
        entity.HasIndex(x=>new {x.OrganizationId,x.LedgerAccount}).IsUnique().HasDatabaseName("IX_BankLedgerMappings_Ledger");
        entity.HasOne<BankImportAccount>().WithMany().HasForeignKey(x=>new {x.OrganizationId,x.BankAccountId})
            .HasPrincipalKey(x=>new {x.OrganizationId,x.Id}).OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_BankLedgerMappings_Bank");
        entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x=>x.AssignedBy)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_BankLedgerMappings_Actor");
        entity.ToTable("BankLedgerMappings",t=>
        {
            t.HasCheckConstraint("CK_BankLedgerMappings_Id","\"Id\" <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("CK_BankLedgerMappings_Account","\"LedgerAccount\" ~ '^193[0-9]$'");
        });
    }
}
