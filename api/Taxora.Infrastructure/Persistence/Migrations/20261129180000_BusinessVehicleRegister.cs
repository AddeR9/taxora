using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;
namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261129180000_BusinessVehicleRegister")]
public sealed class BusinessVehicleRegister : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        CREATE TABLE "BusinessVehicles" (
            "Id" uuid PRIMARY KEY,
            "OrganizationId" uuid NOT NULL REFERENCES "Organizations" ("Id") ON DELETE RESTRICT,
            "Registration" character varying(6) NOT NULL,
            "Model" character varying(60) NULL,
            "CreatedByUserId" uuid NOT NULL REFERENCES "Users" ("Id") ON DELETE RESTRICT,
            "CreatedAt" timestamp with time zone NOT NULL
        );
        CREATE UNIQUE INDEX "IX_BusinessVehicles_OrganizationId_Registration" ON "BusinessVehicles" ("OrganizationId","Registration");
        CREATE INDEX "IX_BusinessVehicles_CreatedByUserId" ON "BusinessVehicles" ("CreatedByUserId");
        ALTER TABLE "BusinessLoans" ADD COLUMN "VehicleId" uuid NULL REFERENCES "BusinessVehicles" ("Id") ON DELETE RESTRICT;
        CREATE INDEX "IX_BusinessLoans_VehicleId" ON "BusinessLoans" ("VehicleId");
        """);
    protected override void Down(MigrationBuilder migrationBuilder)=>
        throw new System.NotSupportedException("Preserve registered vehicle identities. Use a forward migration.");
}
