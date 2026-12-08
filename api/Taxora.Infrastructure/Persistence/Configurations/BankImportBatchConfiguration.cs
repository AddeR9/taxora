using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class BankImportBatchConfiguration : IEntityTypeConfiguration<BankImportBatch>
{
    public void Configure(EntityTypeBuilder<BankImportBatch> entity)
    {
        entity.HasKey(x=>x.Id);
        entity.Property(x=>x.Fingerprint).HasMaxLength(64);
        entity.HasIndex(x=>new {x.AccountId,x.Fingerprint}).IsUnique();
        entity.HasIndex(x=>new {x.AccountId,x.PeriodStart,x.PeriodEnd});
        entity.HasIndex(x=>x.CreatedByUserId);
        entity.HasOne<BankImportAccount>().WithMany().HasForeignKey(x=>x.AccountId).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x=>x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
