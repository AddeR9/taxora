using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class BankImportTransactionConfiguration : IEntityTypeConfiguration<BankImportTransaction>
{
    public void Configure(EntityTypeBuilder<BankImportTransaction> entity)
    {
        entity.HasKey(x=>x.Id);
        entity.Property(x=>x.Description).HasMaxLength(500);
        entity.Property(x=>x.Amount).HasPrecision(18,2);
        entity.HasIndex(x=>new {x.BatchId,x.RowNumber}).IsUnique();
        entity.HasOne<BankImportBatch>().WithMany().HasForeignKey(x=>x.BatchId).OnDelete(DeleteBehavior.Restrict);
    }
}
