using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;
namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261129170000_BusinessLoanRegister")]
public sealed class BusinessLoanRegister : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE "BusinessLoans" (
            "Id" uuid PRIMARY KEY,
            "OrganizationId" uuid NOT NULL REFERENCES "Organizations" ("Id") ON DELETE RESTRICT,
            "Label" character varying(100) NOT NULL,
            "NormalizedLabel" character varying(100) NOT NULL,
            "Lender" character varying(160) NOT NULL,
            "ReferenceSuffix" character varying(4) NULL,
            "Revision" uuid NOT NULL,
            "CreatedByUserId" uuid NOT NULL REFERENCES "Users" ("Id") ON DELETE RESTRICT,
            "CreatedAt" timestamp with time zone NOT NULL,
            "ArchivedAt" timestamp with time zone NULL
        );
        CREATE UNIQUE INDEX "IX_BusinessLoans_OrganizationId_NormalizedLabel" ON "BusinessLoans" ("OrganizationId","NormalizedLabel");
        CREATE INDEX "IX_BusinessLoans_CreatedByUserId" ON "BusinessLoans" ("CreatedByUserId");
        """);
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.NotSupportedException("Preserve registered loan identities. Use a forward migration.");
}
