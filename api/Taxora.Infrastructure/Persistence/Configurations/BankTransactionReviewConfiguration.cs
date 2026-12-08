using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class BankTransactionReviewConfiguration : IEntityTypeConfiguration<BankTransactionReview>
{
    public void Configure(EntityTypeBuilder<BankTransactionReview> entity)
    {
        entity.HasKey(x=>x.Id);
        entity.Property(x=>x.Decision).HasMaxLength(16);
        entity.Property(x=>x.Category).HasMaxLength(40);
        entity.Property(x=>x.BusinessAmount).HasPrecision(18,2);
        entity.HasIndex(x=>new {x.TransactionId,x.Version}).IsUnique();
        entity.HasIndex(x=>x.ReviewedByUserId);
        entity.HasOne<BankImportTransaction>().WithMany().HasForeignKey(x=>x.TransactionId).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x=>x.ReviewedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
