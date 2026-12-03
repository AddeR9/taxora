using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;
[DbContext(typeof(TaxoraDb))]
[Migration("20261124213000_AgencyReviewSnapshot")]
public sealed class AgencyReviewSnapshot : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<string>("ReviewBeforeJson", "AccountingDocuments", type: "text", nullable: true);
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn("ReviewBeforeJson", "AccountingDocuments");
}
