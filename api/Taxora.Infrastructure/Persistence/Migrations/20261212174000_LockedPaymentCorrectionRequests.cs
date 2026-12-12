using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;
namespace Taxora.Api.Migrations;
[DbContext(typeof(TaxoraDb))]
[Migration("20261212174000_LockedPaymentCorrectionRequests")]
public sealed class LockedPaymentCorrectionRequests : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        CREATE TABLE "LockedPaymentCorrections" (
          "Id" uuid PRIMARY KEY,
          "OrganizationId" uuid NOT NULL,
          "EventId" uuid NOT NULL,
          "RequestedBy" uuid NOT NULL,
          "RequestedAt" timestamptz NOT NULL,
          "ReplacementPaymentDate" date NULL,
          "ReplacementAmount" numeric NULL,
          CONSTRAINT "FK_LockedPaymentCorrections_Events" FOREIGN KEY ("OrganizationId","EventId")
            REFERENCES "AccountingEvents" ("OrganizationId","Id") ON DELETE RESTRICT,
          CONSTRAINT "FK_LockedPaymentCorrections_RequestedBy" FOREIGN KEY ("RequestedBy")
            REFERENCES "Users" ("Id") ON DELETE RESTRICT,
          CONSTRAINT "CK_LockedPaymentCorrections_Replacement" CHECK (("ReplacementPaymentDate" IS NULL AND "ReplacementAmount" IS NULL) OR ("ReplacementPaymentDate" IS NOT NULL AND "ReplacementPaymentDate" > DATE '0001-01-01' AND "ReplacementAmount" IS NOT NULL AND "ReplacementAmount" > 0 AND "ReplacementAmount" <= 9999999999999999.99 AND "ReplacementAmount" = trunc("ReplacementAmount", 2)))
        );
        CREATE UNIQUE INDEX "IX_LockedPaymentCorrections_OrganizationId_EventId" ON "LockedPaymentCorrections" ("OrganizationId","EventId");
        CREATE INDEX "IX_LockedPaymentCorrections_RequestedBy" ON "LockedPaymentCorrections" ("RequestedBy");
        """);
    protected override void Down(MigrationBuilder migrationBuilder)=>
        throw new System.NotSupportedException("Preserve correction requests.");
}
