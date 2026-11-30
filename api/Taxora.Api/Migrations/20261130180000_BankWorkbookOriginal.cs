using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;
namespace Taxora.Api.Migrations;
[DbContext(typeof(TaxoraDb))]
[Migration("20261130180000_BankWorkbookOriginal")]
public sealed class BankWorkbookOriginal : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        ALTER TABLE "BankImportBatches" ADD COLUMN "OriginalWorkbook" bytea NULL;
        ALTER TABLE "BankImportBatches" ADD COLUMN "WorkbookFormat" text NULL;
        """);
    protected override void Down(MigrationBuilder migrationBuilder)=>throw new System.NotSupportedException("Preserve bank original evidence.");
}
