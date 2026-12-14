using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261214181000_BankFormatInstituteHint")]
public sealed class BankFormatInstituteHint : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        ALTER TABLE "BankImportFormatVersions" ADD COLUMN "InstituteHint" varchar(100);
        """);
    protected override void Down(MigrationBuilder migrationBuilder)=>throw new NotSupportedException("Preserve approved institute history.");
}
