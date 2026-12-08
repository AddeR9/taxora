using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261123213000_AkarnetCloudLoginGrants")]
public sealed class AkarnetCloudLoginGrants : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "AkarnetLoginGrants",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                IssuedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ConsumedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AkarnetLoginGrants", x => x.Id);
                table.ForeignKey("FK_AkarnetLoginGrants_Organizations_OrganizationId",
                    x => x.OrganizationId, "Organizations", "Id", onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_AkarnetLoginGrants_Users_UserId",
                    x => x.UserId, "Users", "Id", onDelete: ReferentialAction.Restrict);
                table.CheckConstraint("CK_AkarnetLoginGrants_Status",
                    "\"Status\" IN ('pending', 'consumed', 'revoked')");
            });

        migrationBuilder.CreateIndex("IX_AkarnetLoginGrants_OrganizationId_Status",
            "AkarnetLoginGrants", new[] { "OrganizationId", "Status" });
        migrationBuilder.CreateIndex("IX_AkarnetLoginGrants_ExpiresAt",
            "AkarnetLoginGrants", "ExpiresAt");
        migrationBuilder.CreateIndex("IX_AkarnetLoginGrants_UserId",
            "AkarnetLoginGrants", "UserId");
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable("AkarnetLoginGrants");
}
