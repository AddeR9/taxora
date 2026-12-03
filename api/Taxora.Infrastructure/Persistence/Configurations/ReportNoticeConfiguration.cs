using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class ReportNoticeConfiguration : IEntityTypeConfiguration<ReportNotice>
{
    public void Configure(EntityTypeBuilder<ReportNotice> entity)
    {
        entity.HasKey(x => x.Id);
        entity.HasIndex(x => new { x.UserId, x.CreatedAt });
        entity.HasOne<TaxoraUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        entity.Property(x => x.Message).HasMaxLength(400);
    }
}
