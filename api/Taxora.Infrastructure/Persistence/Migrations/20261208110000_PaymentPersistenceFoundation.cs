using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261208110000_PaymentPersistenceFoundation")]
public sealed class PaymentPersistenceFoundation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE "Payments" (
          "Id" uuid NOT NULL,
          "OrganizationId" uuid NOT NULL,
          "EvidenceId" uuid NOT NULL,
          "Direction" integer NOT NULL,
          "Amount" numeric NOT NULL,
          "PaymentDate" date NOT NULL,
          CONSTRAINT "PK_Payments" PRIMARY KEY ("Id"),
          CONSTRAINT "AK_Payments_TenantIdDirection" UNIQUE ("OrganizationId", "Id", "Direction"),
          CONSTRAINT "CK_Payments_Amount" CHECK ("Amount" > 0 AND "Amount" <= 9999999999999999.99 AND "Amount" = trunc("Amount", 2)),
          CONSTRAINT "CK_Payments_Direction" CHECK ("Direction" IN (0, 1)),
          CONSTRAINT "CK_Payments_Identity" CHECK ("Id" <> '00000000-0000-0000-0000-000000000000' AND "EvidenceId" <> '00000000-0000-0000-0000-000000000000'),
          CONSTRAINT "CK_Payments_Date" CHECK ("PaymentDate" > DATE '0001-01-01'),
          CONSTRAINT "FK_Payments_Organizations" FOREIGN KEY ("OrganizationId") REFERENCES "Organizations" ("Id") ON DELETE RESTRICT
        );
        CREATE UNIQUE INDEX "IX_Payments_OrganizationId_EvidenceId" ON "Payments" ("OrganizationId", "EvidenceId");
        CREATE TABLE "SettlementDocuments" (
          "OrganizationId" uuid NOT NULL,
          "DocumentId" uuid NOT NULL,
          "Revision" uuid NOT NULL,
          "Direction" integer NOT NULL,
          "GrossAmount" numeric NOT NULL,
          CONSTRAINT "PK_SettlementDocuments" PRIMARY KEY ("OrganizationId", "DocumentId", "Revision"),
          CONSTRAINT "AK_SettlementDocuments_TenantRevisionDirection" UNIQUE ("OrganizationId", "DocumentId", "Revision", "Direction"),
          CONSTRAINT "CK_SettlementDocuments_Amount" CHECK ("GrossAmount" > 0 AND "GrossAmount" <= 9999999999999999.99 AND "GrossAmount" = trunc("GrossAmount", 2)),
          CONSTRAINT "CK_SettlementDocuments_Direction" CHECK ("Direction" IN (0, 1)),
          CONSTRAINT "CK_SettlementDocuments_Identity" CHECK ("DocumentId" <> '00000000-0000-0000-0000-000000000000' AND "Revision" <> '00000000-0000-0000-0000-000000000000'),
          CONSTRAINT "FK_SettlementDocuments_Organizations" FOREIGN KEY ("OrganizationId") REFERENCES "Organizations" ("Id") ON DELETE RESTRICT
        );
        CREATE TABLE "PaymentAllocations" (
          "Id" uuid NOT NULL,
          "OrganizationId" uuid NOT NULL,
          "PaymentId" uuid NOT NULL,
          "DocumentId" uuid NOT NULL,
          "DocumentRevision" uuid NOT NULL,
          "Direction" integer NOT NULL,
          "Amount" numeric NOT NULL,
          "ConfirmedBy" uuid NOT NULL,
          "ConfirmedAt" timestamp with time zone NOT NULL,
          "ReleasedBy" uuid NULL,
          "ReleasedAt" timestamp with time zone NULL,
          CONSTRAINT "PK_PaymentAllocations" PRIMARY KEY ("Id"),
          CONSTRAINT "CK_PaymentAllocations_Amount" CHECK ("Amount" > 0 AND "Amount" <= 9999999999999999.99 AND "Amount" = trunc("Amount", 2)),
          CONSTRAINT "CK_PaymentAllocations_Identity" CHECK ("Id" <> '00000000-0000-0000-0000-000000000000'),
          CONSTRAINT "CK_PaymentAllocations_Release" CHECK (("ReleasedBy" IS NULL AND "ReleasedAt" IS NULL) OR ("ReleasedBy" IS NOT NULL AND "ReleasedAt" IS NOT NULL AND "ReleasedAt" >= "ConfirmedAt")),
          CONSTRAINT "FK_PaymentAllocations_Payments" FOREIGN KEY ("OrganizationId", "PaymentId", "Direction") REFERENCES "Payments" ("OrganizationId", "Id", "Direction") ON DELETE RESTRICT,
          CONSTRAINT "FK_PaymentAllocations_SettlementDocuments" FOREIGN KEY ("OrganizationId", "DocumentId", "DocumentRevision", "Direction") REFERENCES "SettlementDocuments" ("OrganizationId", "DocumentId", "Revision", "Direction") ON DELETE RESTRICT,
          CONSTRAINT "FK_PaymentAllocations_ConfirmedBy" FOREIGN KEY ("ConfirmedBy") REFERENCES "Users" ("Id") ON DELETE RESTRICT,
          CONSTRAINT "FK_PaymentAllocations_ReleasedBy" FOREIGN KEY ("ReleasedBy") REFERENCES "Users" ("Id") ON DELETE RESTRICT
        );
        CREATE INDEX "IX_PaymentAllocations_Payment" ON "PaymentAllocations" ("OrganizationId", "PaymentId", "Direction");
        CREATE INDEX "IX_PaymentAllocations_Document" ON "PaymentAllocations" ("OrganizationId", "DocumentId", "DocumentRevision", "Direction");
        CREATE INDEX "IX_PaymentAllocations_ConfirmedBy" ON "PaymentAllocations" ("ConfirmedBy");
        CREATE INDEX "IX_PaymentAllocations_ReleasedBy" ON "PaymentAllocations" ("ReleasedBy");
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.NotSupportedException("Preserve payment and settlement evidence.");
}
