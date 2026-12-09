using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class FiscalPeriodRecordConfiguration : IEntityTypeConfiguration<FiscalPeriodRecord>
{
    public void Configure(EntityTypeBuilder<FiscalPeriodRecord> entity)
    {
        entity.HasKey(x => new { x.OrganizationId, x.FiscalYearId, x.Month });
        entity.Property(x => x.OrganizationId).ValueGeneratedNever();
        entity.Property(x => x.FiscalYearId).ValueGeneratedNever();
        entity.Property(x => x.Month).ValueGeneratedNever();
        entity.HasAlternateKey(x => new { x.OrganizationId, x.FiscalYearId, x.Month, x.OpenRevision }).HasName("AK_FiscalPeriods_OpenRevision");
        entity.HasIndex(x => x.LockedBy);
        entity.ToTable("FiscalPeriods", t =>
        {
            t.HasCheckConstraint("CK_FiscalPeriods_Month", "\"Month\" BETWEEN 1 AND 12");
            t.HasCheckConstraint("CK_FiscalPeriods_Revisions", "\"OpenRevision\" <> '00000000-0000-0000-0000-000000000000' AND \"Revision\" <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("CK_FiscalPeriods_Lock", "(\"LockedBy\" IS NULL AND \"LockedAt\" IS NULL AND \"Revision\" = \"OpenRevision\") OR (\"LockedBy\" IS NOT NULL AND \"LockedAt\" IS NOT NULL AND \"Revision\" <> \"OpenRevision\")");
        });
        entity.HasOne<FiscalYearRecord>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.FiscalYearId }).HasPrincipalKey(x => new { x.OrganizationId, x.Id }).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_FiscalPeriods_FiscalYears");
        entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.LockedBy).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_FiscalPeriods_LockedBy");
    }
}
