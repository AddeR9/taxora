using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Configurations;

internal sealed class JournalReversalLineRecordConfiguration : IEntityTypeConfiguration<JournalReversalLineRecord>
{
    public void Configure(EntityTypeBuilder<JournalReversalLineRecord> entity)
    {
        entity.HasKey(x => new { x.OrganizationId, x.JournalReversalId, x.LineNumber });
        entity.Property(x => x.OrganizationId).ValueGeneratedNever();
        entity.Property(x => x.JournalReversalId).ValueGeneratedNever();
        entity.Property(x => x.LineNumber).ValueGeneratedNever();
        entity.Property(x => x.Account).IsRequired().HasMaxLength(4);
        entity.Property(x => x.Amount).HasColumnType("numeric");
        entity.ToTable("JournalReversalLines", t =>
        {
            t.HasCheckConstraint("CK_JournalReversalLines_Amount", "\"Amount\" > 0 AND \"Amount\" <= 9999999999999999.99 AND \"Amount\" = trunc(\"Amount\", 2)");
            t.HasCheckConstraint("CK_JournalReversalLines_Side", "\"Side\" IN (0, 1)");
            t.HasCheckConstraint("CK_JournalReversalLines_Account", "\"Account\" ~ '^[1-9][0-9]{3}$'");
            t.HasCheckConstraint("CK_JournalReversalLines_Number", "\"LineNumber\" BETWEEN 1 AND 1000");
        });
        entity.HasOne<JournalReversalRecord>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.JournalReversalId }).HasPrincipalKey(x => new { x.OrganizationId, x.Id }).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_JournalReversalLines_Reversal");
    }
}
