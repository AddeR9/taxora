using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261208120000_AccountingEventPersistence")]
public sealed class AccountingEventPersistence : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE "PaymentAllocations" ADD CONSTRAINT "AK_PaymentAllocations_TenantId" UNIQUE ("OrganizationId", "Id");
        CREATE TABLE "AccountingEvents" (
          "Id" uuid NOT NULL,
          "OrganizationId" uuid NOT NULL,
          "PaymentId" uuid NOT NULL,
          "PaymentEvidenceId" uuid NOT NULL,
          "AllocationId" uuid NOT NULL,
          "DocumentId" uuid NOT NULL,
          "DocumentRevision" uuid NOT NULL,
          "Direction" integer NOT NULL,
          "Amount" numeric NOT NULL,
          "OccurredOn" date NOT NULL,
          "EvidenceConfirmedBy" uuid NOT NULL,
          "EvidenceConfirmedAt" timestamp with time zone NOT NULL,
          "RegisteredBy" uuid NOT NULL,
          "RegisteredAt" timestamp with time zone NOT NULL,
          CONSTRAINT "PK_AccountingEvents" PRIMARY KEY ("Id"),
          CONSTRAINT "CK_AccountingEvents_Amount" CHECK ("Amount" > 0 AND "Amount" <= 9999999999999999.99 AND "Amount" = trunc("Amount", 2)),
          CONSTRAINT "CK_AccountingEvents_Direction" CHECK ("Direction" IN (0, 1)),
          CONSTRAINT "CK_AccountingEvents_Date" CHECK ("OccurredOn" > DATE '0001-01-01'),
          CONSTRAINT "CK_AccountingEvents_Audit" CHECK ("RegisteredAt" >= "EvidenceConfirmedAt"),
          CONSTRAINT "CK_AccountingEvents_Identity" CHECK ("Id" <> '00000000-0000-0000-0000-000000000000' AND "PaymentId" <> '00000000-0000-0000-0000-000000000000' AND "PaymentEvidenceId" <> '00000000-0000-0000-0000-000000000000' AND "DocumentId" <> '00000000-0000-0000-0000-000000000000' AND "DocumentRevision" <> '00000000-0000-0000-0000-000000000000' AND "EvidenceConfirmedBy" <> '00000000-0000-0000-0000-000000000000' AND "RegisteredBy" <> '00000000-0000-0000-0000-000000000000'),
          CONSTRAINT "FK_AccountingEvents_Allocations" FOREIGN KEY ("OrganizationId", "AllocationId") REFERENCES "PaymentAllocations" ("OrganizationId", "Id") ON DELETE RESTRICT,
          CONSTRAINT "FK_AccountingEvents_RegisteredBy" FOREIGN KEY ("RegisteredBy") REFERENCES "Users" ("Id") ON DELETE RESTRICT
        );
        CREATE UNIQUE INDEX "IX_AccountingEvents_OrganizationId_AllocationId" ON "AccountingEvents" ("OrganizationId", "AllocationId");
        CREATE INDEX "IX_AccountingEvents_RegisteredBy" ON "AccountingEvents" ("RegisteredBy");
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.NotSupportedException("Preserve registered economic events.");
}
