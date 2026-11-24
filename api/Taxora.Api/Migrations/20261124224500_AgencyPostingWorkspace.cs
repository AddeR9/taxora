using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;
[DbContext(typeof(TaxoraDb))]
[Migration("20261124224500_AgencyPostingWorkspace")]
public sealed class AgencyPostingWorkspace : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>("PostingJson", "AccountingDocuments", type: "text", nullable: true);
        migrationBuilder.AddColumn<string>("ReviewHistoryJson", "AccountingDocuments", type: "text", nullable: true);
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn("PostingJson", "AccountingDocuments");
        migrationBuilder.DropColumn("ReviewHistoryJson", "AccountingDocuments");
    }
}
