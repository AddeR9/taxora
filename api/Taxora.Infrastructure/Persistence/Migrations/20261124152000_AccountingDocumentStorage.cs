using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261124152000_AccountingDocumentStorage")]
public sealed class AccountingDocumentStorage : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "AccountingDocuments",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                UploadedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                FileName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                ContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                ObjectKey = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                Sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                ByteLength = table.Column<long>(type: "bigint", nullable: false),
                Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Period = table.Column<DateOnly>(type: "date", nullable: true),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ExcludedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ExcludedByUserId = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AccountingDocuments", x => x.Id);
                table.ForeignKey("FK_AccountingDocuments_Organizations_OrganizationId", x => x.OrganizationId, "Organizations", "Id", onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_AccountingDocuments_Users_UploadedByUserId", x => x.UploadedByUserId, "Users", "Id", onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_AccountingDocuments_Users_ExcludedByUserId", x => x.ExcludedByUserId, "Users", "Id", onDelete: ReferentialAction.Restrict);
            });
        migrationBuilder.CreateIndex("IX_AccountingDocuments_OrganizationId_Sha256", "AccountingDocuments", new[] { "OrganizationId", "Sha256" }, unique: true);
        migrationBuilder.CreateIndex("IX_AccountingDocuments_OrganizationId_Period", "AccountingDocuments", new[] { "OrganizationId", "Period" });
        migrationBuilder.CreateIndex("IX_AccountingDocuments_ObjectKey", "AccountingDocuments", "ObjectKey", unique: true);
        migrationBuilder.CreateIndex("IX_AccountingDocuments_UploadedByUserId", "AccountingDocuments", "UploadedByUserId");
        migrationBuilder.CreateIndex("IX_AccountingDocuments_ExcludedByUserId", "AccountingDocuments", "ExcludedByUserId");
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable("AccountingDocuments");
}
