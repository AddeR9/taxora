using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class EmailLoginCodeConfiguration : IEntityTypeConfiguration<EmailLoginCode>
{
    public void Configure(EntityTypeBuilder<EmailLoginCode> entity)
    {
        entity.HasKey(x => x.Id);
        entity.HasIndex(x => new { x.NormalizedEmail, x.CreatedAt });
        entity.Property(x => x.NormalizedEmail).HasMaxLength(254);
        entity.Property(x => x.CodeHash).HasMaxLength(64);
    }
}
