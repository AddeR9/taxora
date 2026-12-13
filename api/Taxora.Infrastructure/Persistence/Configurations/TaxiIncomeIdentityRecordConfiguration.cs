using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class TaxiIncomeIdentityRecordConfiguration : IEntityTypeConfiguration<TaxiIncomeIdentityRecord>
{
    public void Configure(EntityTypeBuilder<TaxiIncomeIdentityRecord> entity)
    {
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.ProviderAccountKey).IsRequired().HasMaxLength(200).UseCollation("C");
        entity.Property(x => x.ExternalEventKey).IsRequired().HasMaxLength(200).UseCollation("C");
        entity.HasIndex(x => new { x.OrganizationId, x.Provider, x.ProviderAccountKey, x.Kind, x.ExternalEventKey })
            .IsUnique().HasDatabaseName("IX_TaxiIncomeIdentities_ProviderEvent");
        entity.HasIndex(x => x.ReservedBy);
        entity.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_TaxiIncomeIdentities_Organization");
        entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.ReservedBy)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_TaxiIncomeIdentities_Actor");
        entity.ToTable("TaxiIncomeIdentities", t =>
        {
            t.HasCheckConstraint("CK_TaxiIncomeIdentities_Identity", "\"Id\" <> '00000000-0000-0000-0000-000000000000' AND \"ReportId\" <> '00000000-0000-0000-0000-000000000000' AND \"SourceRevision\" <> '00000000-0000-0000-0000-000000000000' AND \"EvidenceId\" <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("CK_TaxiIncomeIdentities_Keys", "\"ProviderAccountKey\" COLLATE \"C\" ~ '^[!-~]{1,200}$' AND \"ExternalEventKey\" COLLATE \"C\" ~ '^[!-~]{1,200}$'");
            t.HasCheckConstraint("CK_TaxiIncomeIdentities_Provider", "\"Provider\" IN (0,1,2)");
            t.HasCheckConstraint("CK_TaxiIncomeIdentities_Kind", "\"Kind\" IN (0,1,2,3)");
        });
    }
}
