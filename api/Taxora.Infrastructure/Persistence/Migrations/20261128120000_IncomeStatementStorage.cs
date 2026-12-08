using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;
namespace Taxora.Api.Migrations;
[DbContext(typeof(TaxoraDb))]
[Migration("20261128120000_IncomeStatementStorage")]
public sealed class IncomeStatementStorage : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<string>(name: "IncomeStatementJson", table: "AccountingDocuments", type: "text", nullable: true);
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.NotSupportedException("Preserve original income report interpretations. Use a forward migration.");
}
