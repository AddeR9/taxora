using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class JournalReversalRecordConfiguration : IEntityTypeConfiguration<JournalReversalRecord>
{
    public void Configure(EntityTypeBuilder<JournalReversalRecord> entity)
    {
        entity.HasKey(x => x.Id);
        entity.Property(x => x.ReplacementRequired).HasDefaultValue(false);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Reason).IsRequired().HasMaxLength(500);
        entity.Property(x => x.TotalDebit).HasColumnType("numeric");
        entity.Property(x => x.TotalCredit).HasColumnType("numeric");
        entity.Property(x => x.RegistrationNumber).HasDefaultValue(0L);
        entity.HasAlternateKey(x => new { x.OrganizationId, x.Id }).HasName("AK_JournalReversals_TenantId");
        entity.HasIndex(x => new { x.OrganizationId, x.FiscalYearId, x.RegistrationNumber }).IsUnique().HasDatabaseName("IX_JournalReversals_Registration");
        entity.HasIndex(x => new { x.OrganizationId, x.OriginalEntryId }).IsUnique();
        entity.HasIndex(x => new { x.OrganizationId, x.FiscalYearId, x.Month, x.PeriodRevision }).HasDatabaseName("IX_JournalReversals_Period");
        entity.HasIndex(x => x.RegisteredBy);
        entity.ToTable("JournalReversals", t =>
        {
            t.HasCheckConstraint("CK_JournalReversals_Identity", "\"Id\" <> '00000000-0000-0000-0000-000000000000' AND \"Id\" <> \"OriginalEntryId\"");
            t.HasCheckConstraint("CK_JournalReversals_Number", "\"OriginalRegistrationNumber\" > 0 AND \"RegistrationNumber\" > \"OriginalRegistrationNumber\"");
            t.HasCheckConstraint("CK_JournalReversals_Period", "\"FiscalYearId\" = \"OriginalFiscalYearId\" AND \"FiscalYear\" BETWEEN 1 AND 9999 AND \"Month\" BETWEEN 1 AND 12 AND EXTRACT(YEAR FROM \"AccountingDate\") = \"FiscalYear\" AND EXTRACT(MONTH FROM \"AccountingDate\") = \"Month\"");
            t.HasCheckConstraint("CK_JournalReversals_Date", "\"AccountingDate\" > DATE '0001-01-01'");
            t.HasCheckConstraint("CK_JournalReversals_Reason", "length(btrim(\"Reason\")) > 0 AND \"Reason\" = btrim(\"Reason\") AND \"Reason\" !~ '[[:cntrl:]]'");
            t.HasCheckConstraint("CK_JournalReversals_Totals", "\"TotalDebit\" > 0 AND \"TotalDebit\" <= 9999999999999999.99 AND \"TotalDebit\" = trunc(\"TotalDebit\", 2) AND \"TotalDebit\" = \"TotalCredit\"");
        });
        entity.HasOne<JournalEntryRecord>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.OriginalEntryId }).HasPrincipalKey(x => new { x.OrganizationId, x.Id }).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_JournalReversals_Original");
        entity.HasOne<FiscalPeriodRecord>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.FiscalYearId, x.Month, x.PeriodRevision }).HasPrincipalKey(x => new { x.OrganizationId, x.FiscalYearId, x.Month, x.OpenRevision }).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_JournalReversals_Period");
        entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.RegisteredBy).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_JournalReversals_RegisteredBy");
    }
}
