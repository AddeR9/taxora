using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class ManualExpenseDraftConfiguration : IEntityTypeConfiguration<ManualExpenseDraft>
{
    public void Configure(EntityTypeBuilder<ManualExpenseDraft> entity)
    {
        entity.HasKey(x=>x.Id);
        entity.Property(x=>x.Merchant).HasMaxLength(160);
        entity.Property(x=>x.Amount).HasPrecision(18,2);
        entity.Property(x=>x.Category).HasMaxLength(40);
        entity.Property(x=>x.Payment).HasMaxLength(16);
        entity.Property(x=>x.Note).HasMaxLength(500);
        entity.HasIndex(x=>new {x.OrganizationId,x.ExpenseDate});
        entity.HasIndex(x=>x.DocumentId);
        entity.HasIndex(x=>x.CreatedByUserId);
        entity.HasOne<Organization>().WithMany().HasForeignKey(x=>x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<AccountingDocument>().WithMany().HasForeignKey(x=>x.DocumentId).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x=>x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
