using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class OrganizationAccountingProfileRecordConfiguration : IEntityTypeConfiguration<OrganizationAccountingProfileRecord>
{
    public void Configure(EntityTypeBuilder<OrganizationAccountingProfileRecord> entity)
    {
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.HasIndex(x => new { x.OrganizationId, x.FiscalYearId, x.Version }).IsUnique().HasDatabaseName("IX_AccountingProfiles_YearVersion");
        entity.HasOne<FiscalYearRecord>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.FiscalYearId })
            .HasPrincipalKey(x => new { x.OrganizationId, x.Id }).OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AccountingProfiles_Year");
        entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.AttestedBy)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_AccountingProfiles_Actor");
        entity.ToTable("OrganizationAccountingProfiles", t =>
        {
            t.HasCheckConstraint("CK_AccountingProfiles_Identity", "\"Id\" <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("CK_AccountingProfiles_Version", "\"Version\" > 0");
            t.HasCheckConstraint("CK_AccountingProfiles_Method", "\"Method\" IN (0,1,2)");
            t.HasCheckConstraint("CK_AccountingProfiles_Vat", "\"VatRegistration\" IN (0,1,2) AND \"VatPeriod\" IN (0,1,2,3) AND (\"VatRegistration\" = 1 OR \"VatPeriod\" = 0)");
        });
    }
}
