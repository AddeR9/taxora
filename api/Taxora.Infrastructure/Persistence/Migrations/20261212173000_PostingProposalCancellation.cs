using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;
namespace Taxora.Api.Migrations;
[DbContext(typeof(TaxoraDb))]
[Migration("20261212173000_PostingProposalCancellation")]
public sealed class PostingProposalCancellation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        ALTER TABLE "PostingProposals" ADD COLUMN "CancelledBy" uuid NULL,
          ADD COLUMN "CancelledAt" timestamptz NULL;
        ALTER TABLE "PostingProposals" ADD CONSTRAINT "FK_PostingProposals_CancelledBy"
          FOREIGN KEY ("CancelledBy") REFERENCES "Users" ("Id") ON DELETE RESTRICT;
        CREATE INDEX "IX_PostingProposals_CancelledBy" ON "PostingProposals" ("CancelledBy");
        ALTER TABLE "PostingProposals" ADD CONSTRAINT "CK_PostingProposals_Cancellation"
          CHECK (("CancelledAt" IS NULL AND "CancelledBy" IS NULL) OR
                 ("CancelledAt" IS NOT NULL AND "CancelledBy" IS NOT NULL AND "CancelledAt" >= "ConfirmedAt"));
        """);
    protected override void Down(MigrationBuilder migrationBuilder)=>
        throw new System.NotSupportedException("Preserve posting proposal cancellation history.");
}
