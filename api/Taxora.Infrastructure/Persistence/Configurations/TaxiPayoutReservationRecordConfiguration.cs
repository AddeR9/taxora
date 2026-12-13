using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class TaxiPayoutReservationRecordConfiguration : IEntityTypeConfiguration<TaxiPayoutReservationRecord>
{
    public void Configure(EntityTypeBuilder<TaxiPayoutReservationRecord> e)
    {
        e.HasKey(x=>x.Id);
        e.Property(x=>x.Id).ValueGeneratedNever();
        e.Property(x=>x.Amount).HasColumnType("numeric");
        e.Property(x=>x.Reference).IsRequired().HasMaxLength(500).UseCollation("C");
        e.HasIndex(x=>x.IdentityId).IsUnique().HasFilter("\"ReleasedAt\" IS NULL").HasDatabaseName("IX_TaxiPayoutReservations_Identity");
        e.HasIndex(x=>x.TransactionId).IsUnique().HasFilter("\"ReleasedAt\" IS NULL").HasDatabaseName("IX_TaxiPayoutReservations_Transaction");
        e.HasIndex(x=>x.OrganizationId).HasDatabaseName("IX_TaxiPayoutReservations_Organization");
        e.HasIndex(x=>x.MappingId).HasDatabaseName("IX_TaxiPayoutReservations_Mapping");
        e.HasIndex(x=>x.ReservedBy).HasDatabaseName("IX_TaxiPayoutReservations_Actor");
        e.HasIndex(x=>x.ReleasedBy).HasDatabaseName("IX_TaxiPayoutReservations_ReleaseActor");
        e.HasOne<Organization>().WithMany().HasForeignKey(x=>x.OrganizationId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_TaxiPayoutReservations_Organization");
        e.HasOne<TaxiIncomeIdentityRecord>().WithMany().HasForeignKey(x=>x.IdentityId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_TaxiPayoutReservations_Identity");
        e.HasOne<BankImportTransaction>().WithMany().HasForeignKey(x=>x.TransactionId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_TaxiPayoutReservations_Transaction");
        e.HasOne<BankLedgerMappingRecord>().WithMany().HasForeignKey(x=>x.MappingId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_TaxiPayoutReservations_Mapping");
        e.HasOne<TaxoraUser>().WithMany().HasForeignKey(x=>x.ReservedBy).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_TaxiPayoutReservations_Actor");
        e.HasOne<TaxoraUser>().WithMany().HasForeignKey(x=>x.ReleasedBy).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_TaxiPayoutReservations_ReleaseActor");
        e.ToTable("TaxiPayoutReservations",t=>
        {
            t.HasCheckConstraint("CK_TaxiPayoutReservations_Identity","\"Id\" <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("CK_TaxiPayoutReservations_Amount","\"Amount\" > 0 AND \"Amount\" <= 9999999999999999.99 AND \"Amount\" = trunc(\"Amount\",2)");
            t.HasCheckConstraint("CK_TaxiPayoutReservations_Date","\"Earliest\" > DATE '0001-01-01' AND \"Latest\" - \"Earliest\" BETWEEN 0 AND 31 AND \"BookingDate\" BETWEEN \"Earliest\" AND \"Latest\"");
            t.HasCheckConstraint("CK_TaxiPayoutReservations_Reference","length(btrim(\"Reference\")) > 0");
            t.HasCheckConstraint("CK_TaxiPayoutReservations_Release","(\"ReleasedBy\" IS NULL AND \"ReleasedAt\" IS NULL) OR (\"ReleasedBy\" IS NOT NULL AND \"ReleasedAt\" IS NOT NULL AND \"ReleasedAt\" >= \"ReservedAt\")");
        });
    }
}
