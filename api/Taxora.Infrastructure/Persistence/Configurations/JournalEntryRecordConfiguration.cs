using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class JournalEntryRecordConfiguration : IEntityTypeConfiguration<JournalEntryRecord>
{
    public void Configure(EntityTypeBuilder<JournalEntryRecord> entity)
    {
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Description).IsRequired().HasMaxLength(500);
        entity.Property(x => x.RuleVersion).IsRequired().HasMaxLength(100);
        entity.Property(x => x.TotalDebit).HasColumnType("numeric");
        entity.Property(x => x.TotalCredit).HasColumnType("numeric");
        entity.Property(x => x.RegistrationNumber).HasDefaultValue(0L);
        entity.HasAlternateKey(x => new { x.OrganizationId, x.Id }).HasName("AK_JournalEntries_TenantId");
        entity.HasIndex(x => new { x.OrganizationId, x.FiscalYearId, x.RegistrationNumber }).IsUnique().HasDatabaseName("IX_JournalEntries_Registration");
        entity.HasIndex(x => new { x.OrganizationId, x.PostingId }).IsUnique();
        entity.HasIndex(x => new { x.OrganizationId, x.EventId }).IsUnique();
        entity.HasIndex(x => new { x.OrganizationId, x.FiscalYearId, x.Month, x.PeriodRevision }).HasDatabaseName("IX_JournalEntries_Period");
        entity.HasIndex(x => x.ConfirmedBy);
        entity.HasIndex(x => x.RegisteredBy);
        entity.ToTable("JournalEntries", t =>
        {
            t.HasCheckConstraint("CK_JournalEntries_Identity", "\"Id\" <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("CK_JournalEntries_RegistrationNumber", "\"RegistrationNumber\" > 0");
            t.HasCheckConstraint("CK_JournalEntries_Period", "\"FiscalYear\" BETWEEN 1 AND 9999 AND \"Month\" BETWEEN 1 AND 12 AND EXTRACT(YEAR FROM \"AccountingDate\") = \"FiscalYear\" AND EXTRACT(MONTH FROM \"AccountingDate\") = \"Month\"");
            t.HasCheckConstraint("CK_JournalEntries_Dates", "\"AccountingDate\" > DATE '0001-01-01' AND \"EconomicDate\" > DATE '0001-01-01' AND \"RegisteredAt\" >= \"ConfirmedAt\"");
            t.HasCheckConstraint("CK_JournalEntries_Description", "length(btrim(\"Description\")) > 0 AND \"Description\" = btrim(\"Description\")");
            t.HasCheckConstraint("CK_JournalEntries_RuleVersion", "length(btrim(\"RuleVersion\")) > 0 AND \"RuleVersion\" = btrim(\"RuleVersion\")");
            t.HasCheckConstraint("CK_JournalEntries_Totals", "\"TotalDebit\" > 0 AND \"TotalDebit\" <= 9999999999999999.99 AND \"TotalDebit\" = trunc(\"TotalDebit\", 2) AND \"TotalDebit\" = \"TotalCredit\"");
        });
        entity.HasOne<PostingRecord>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.PostingId }).HasPrincipalKey(x => new { x.OrganizationId, x.Id }).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_JournalEntries_Postings");
        entity.HasOne<AccountingEventRecord>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.EventId }).HasPrincipalKey(x => new { x.OrganizationId, x.Id }).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_JournalEntries_Events");
        entity.HasOne<FiscalPeriodRecord>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.FiscalYearId, x.Month, x.PeriodRevision }).HasPrincipalKey(x => new { x.OrganizationId, x.FiscalYearId, x.Month, x.OpenRevision }).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_JournalEntries_Periods");
        entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.ConfirmedBy).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_JournalEntries_ConfirmedBy");
        entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.RegisteredBy).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_JournalEntries_RegisteredBy");
    }
}
