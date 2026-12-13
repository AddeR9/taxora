using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class BankImportAccountConfiguration : IEntityTypeConfiguration<BankImportAccount>
{
    public void Configure(EntityTypeBuilder<BankImportAccount> entity)
    {
        entity.HasKey(x=>x.Id);
        entity.HasAlternateKey(x=>new {x.OrganizationId,x.Id}).HasName("AK_BankImportAccounts_TenantId");
        entity.Property(x=>x.Label).HasMaxLength(80);
        entity.Property(x=>x.NormalizedLabel).HasMaxLength(80);
        entity.Property(x=>x.Kind).HasMaxLength(16);
        entity.HasIndex(x=>new {x.OrganizationId,x.NormalizedLabel}).IsUnique();
        entity.Property(x=>x.BankIdentity).HasMaxLength(64);
        entity.HasIndex(x=>new {x.OrganizationId,x.BankIdentity}).IsUnique();
        entity.HasIndex(x=>x.CreatedByUserId);
        entity.HasOne<Organization>().WithMany().HasForeignKey(x=>x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x=>x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
