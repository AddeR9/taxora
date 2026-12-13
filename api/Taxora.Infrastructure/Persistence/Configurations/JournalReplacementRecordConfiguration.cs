using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class JournalReplacementRecordConfiguration : IEntityTypeConfiguration<JournalReplacementRecord>
{
    public void Configure(EntityTypeBuilder<JournalReplacementRecord> entity)
    {
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.RegistrationNumber).HasDefaultValue(0L);
        entity.Property(x => x.ExpenseAccount).IsRequired().HasMaxLength(4);
        entity.HasIndex(x => new { x.OrganizationId, x.ReversalId }).IsUnique();
        entity.HasIndex(x => new { x.OrganizationId, x.FiscalYearId, x.RegistrationNumber }).IsUnique().HasDatabaseName("IX_JournalReplacements_Registration");
        entity.ToTable("JournalReplacements", t =>
        {
            t.HasCheckConstraint("CK_JournalReplacements_Identity", "\"Id\" <> '00000000-0000-0000-0000-000000000000' AND \"Id\" <> \"ReversalId\"");
            t.HasCheckConstraint("CK_JournalReplacements_Number", "\"RegistrationNumber\" > 0");
            t.HasCheckConstraint("CK_JournalReplacements_Account", "\"ExpenseAccount\" IN ('5611','5612','5613','5615','5616','5619','6212','6530')");
        });
        entity.HasOne<JournalReversalRecord>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.ReversalId }).HasPrincipalKey(x => new { x.OrganizationId, x.Id }).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_JournalReplacements_Reversal");
    }
}
