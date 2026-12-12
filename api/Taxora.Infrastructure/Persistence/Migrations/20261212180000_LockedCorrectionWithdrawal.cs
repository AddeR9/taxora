using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;
namespace Taxora.Api.Migrations;
[DbContext(typeof(TaxoraDb))]
[Migration("20261212180000_LockedCorrectionWithdrawal")]
public sealed class LockedCorrectionWithdrawal : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        ALTER TABLE "LockedPaymentCorrections" ADD COLUMN "WithdrawnAt" timestamptz NULL,
          ADD COLUMN "WithdrawnBy" uuid NULL;
        ALTER TABLE "LockedPaymentCorrections" ADD CONSTRAINT "FK_LockedPaymentCorrections_WithdrawnBy"
          FOREIGN KEY ("WithdrawnBy") REFERENCES "Users" ("Id") ON DELETE RESTRICT;
        ALTER TABLE "LockedPaymentCorrections" ADD CONSTRAINT "CK_LockedPaymentCorrections_Withdrawal" CHECK (("WithdrawnAt" IS NULL AND "WithdrawnBy" IS NULL) OR ("WithdrawnAt" IS NOT NULL AND "WithdrawnBy" IS NOT NULL AND "WithdrawnAt" >= "RequestedAt"));
        DROP INDEX "IX_LockedPaymentCorrections_OrganizationId_EventId";
        CREATE UNIQUE INDEX "IX_LockedPaymentCorrections_OrganizationId_EventId" ON "LockedPaymentCorrections" ("OrganizationId","EventId")
          WHERE "WithdrawnAt" IS NULL;
        CREATE INDEX "IX_LockedPaymentCorrections_WithdrawnBy" ON "LockedPaymentCorrections" ("WithdrawnBy");
        """);
    protected override void Down(MigrationBuilder migrationBuilder)=>
        throw new System.NotSupportedException("Preserve correction withdrawal history.");
}
