using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class BankAiSuggestionConfiguration : IEntityTypeConfiguration<BankAiSuggestion>
{
    public void Configure(EntityTypeBuilder<BankAiSuggestion> entity)
    {
        entity.ToTable("BankAiSuggestions");
        entity.HasKey(x => x.TransactionId);
        entity.Property(x => x.TransactionId).ValueGeneratedNever();
        entity.Property(x => x.Queue).HasMaxLength(32).IsRequired();
        entity.Property(x => x.Category).HasMaxLength(40);
        entity.Property(x => x.Model).HasMaxLength(128).IsRequired();
        entity.HasOne<BankImportTransaction>().WithMany().HasForeignKey(x => x.TransactionId).OnDelete(DeleteBehavior.Restrict);
    }
}
