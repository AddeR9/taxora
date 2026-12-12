using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class PostingRecordConfiguration : IEntityTypeConfiguration<PostingRecord>
{
    public void Configure(EntityTypeBuilder<PostingRecord> entity)
    {
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.RuleVersion).IsRequired().HasMaxLength(100);
        entity.HasAlternateKey(x => new { x.OrganizationId, x.Id }).HasName("AK_PostingProposals_TenantId");
        entity.HasIndex(x => new { x.OrganizationId, x.EventId }).IsUnique();
        entity.HasIndex(x => new { x.OrganizationId, x.FiscalYearId, x.Month, x.PeriodRevision }).HasDatabaseName("IX_PostingProposals_Period");
        entity.HasIndex(x => x.ConfirmedBy);
        entity.HasIndex(x => x.CancelledBy);
        entity.ToTable("PostingProposals", t =>
        {
            t.HasCheckConstraint("CK_PostingProposals_Cancellation", "(\"CancelledAt\" IS NULL AND \"CancelledBy\" IS NULL) OR (\"CancelledAt\" IS NOT NULL AND \"CancelledBy\" IS NOT NULL AND \"CancelledAt\" >= \"ConfirmedAt\")");
            t.HasCheckConstraint("CK_PostingProposals_Identity", "\"Id\" <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("CK_PostingProposals_Date", "\"AccountingDate\" > DATE '0001-01-01'");
            t.HasCheckConstraint("CK_PostingProposals_RuleVersion", "length(btrim(\"RuleVersion\")) > 0 AND \"RuleVersion\" = btrim(\"RuleVersion\")");
        });
        entity.HasOne<AccountingEventRecord>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.EventId }).HasPrincipalKey(x => new { x.OrganizationId, x.Id }).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_PostingProposals_Events");
        entity.HasOne<FiscalPeriodRecord>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.FiscalYearId, x.Month, x.PeriodRevision }).HasPrincipalKey(x => new { x.OrganizationId, x.FiscalYearId, x.Month, x.OpenRevision }).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_PostingProposals_Periods");
        entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.CancelledBy)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_PostingProposals_CancelledBy");
        entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.ConfirmedBy).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_PostingProposals_ConfirmedBy");
    }
}
