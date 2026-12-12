using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class BankDocumentLinkConfiguration : IEntityTypeConfiguration<BankDocumentLink>
{
    public void Configure(EntityTypeBuilder<BankDocumentLink> entity)
    {
        entity.HasKey(x=>x.Id);
        entity.HasIndex(x=>x.TransactionId).IsUnique().HasFilter("\"ReleasedAt\" IS NULL");
        entity.HasIndex(x=>x.DocumentId).IsUnique().HasFilter("\"ReleasedAt\" IS NULL AND \"SupplementalPaymentId\" IS NULL");
        entity.HasIndex(x=>x.SupplementalPaymentId).IsUnique().HasFilter("\"ReleasedAt\" IS NULL AND \"SupplementalPaymentId\" IS NOT NULL");
        entity.HasOne<PaymentRecord>().WithMany().HasForeignKey(x=>x.SupplementalPaymentId).OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(x=>x.ConfirmedByUserId);
        entity.HasIndex(x=>x.ReleasedByUserId);
        entity.HasOne<BankImportTransaction>().WithMany().HasForeignKey(x=>x.TransactionId).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<AccountingDocument>().WithMany().HasForeignKey(x=>x.DocumentId).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x=>x.ConfirmedByUserId).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x=>x.ReleasedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
