using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;
[DbContext(typeof(TaxoraDb))]
[Migration("20261124203000_AgencyDocumentReview")]
public sealed class AgencyDocumentReview : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>("Revision", "AccountingDocuments", type: "uuid", nullable: false, defaultValue: Guid.Empty);
        migrationBuilder.AddColumn<DateTimeOffset>("ReviewedAt", "AccountingDocuments", type: "timestamp with time zone", nullable: true);
        migrationBuilder.AddColumn<Guid>("ReviewedByUserId", "AccountingDocuments", type: "uuid", nullable: true);
        migrationBuilder.AddColumn<Guid>("ReviewedByAgencyId", "AccountingDocuments", type: "uuid", nullable: true);
        migrationBuilder.CreateIndex("IX_AccountingDocuments_ReviewedByUserId", "AccountingDocuments", "ReviewedByUserId");
        migrationBuilder.CreateIndex("IX_AccountingDocuments_ReviewedByAgencyId", "AccountingDocuments", "ReviewedByAgencyId");
        migrationBuilder.AddForeignKey("FK_AccountingDocuments_Users_ReviewedByUserId", "AccountingDocuments", "ReviewedByUserId", "Users", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
        migrationBuilder.AddForeignKey("FK_AccountingDocuments_AccountingAgencies_ReviewedByAgencyId", "AccountingDocuments", "ReviewedByAgencyId", "AccountingAgencies", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey("FK_AccountingDocuments_Users_ReviewedByUserId", "AccountingDocuments");
        migrationBuilder.DropForeignKey("FK_AccountingDocuments_AccountingAgencies_ReviewedByAgencyId", "AccountingDocuments");
        migrationBuilder.DropIndex("IX_AccountingDocuments_ReviewedByUserId", "AccountingDocuments");
        migrationBuilder.DropIndex("IX_AccountingDocuments_ReviewedByAgencyId", "AccountingDocuments");
        foreach (var column in new[] { "Revision", "ReviewedAt", "ReviewedByUserId", "ReviewedByAgencyId" })
            migrationBuilder.DropColumn(column, "AccountingDocuments");
    }
}
