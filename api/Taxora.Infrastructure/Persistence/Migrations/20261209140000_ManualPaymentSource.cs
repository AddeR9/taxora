using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261209140000_ManualPaymentSource")]
public sealed class ManualPaymentSource : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE "ManualPaymentSources" (
          "OrganizationId" uuid NOT NULL,
          "PaymentId" uuid NOT NULL,
          "Direction" integer NOT NULL,
          "DocumentId" uuid NOT NULL,
          "DocumentRevision" uuid NOT NULL,
          CONSTRAINT "PK_ManualPaymentSources" PRIMARY KEY ("OrganizationId", "PaymentId"),
          CONSTRAINT "CK_ManualPaymentSources_Direction" CHECK ("Direction" = 0),
          CONSTRAINT "FK_ManualPaymentSources_Payments" FOREIGN KEY ("OrganizationId", "PaymentId", "Direction") REFERENCES "Payments" ("OrganizationId", "Id", "Direction") ON DELETE RESTRICT,
          CONSTRAINT "FK_ManualPaymentSources_Documents" FOREIGN KEY ("OrganizationId", "DocumentId", "DocumentRevision", "Direction") REFERENCES "SettlementDocuments" ("OrganizationId", "DocumentId", "Revision", "Direction") ON DELETE RESTRICT
        );
        CREATE UNIQUE INDEX "IX_ManualPaymentSources_OrganizationId_DocumentId" ON "ManualPaymentSources" ("OrganizationId", "DocumentId");
        CREATE INDEX "IX_ManualPaymentSources_Payment" ON "ManualPaymentSources" ("OrganizationId", "PaymentId", "Direction");
        CREATE INDEX "IX_ManualPaymentSources_Document" ON "ManualPaymentSources" ("OrganizationId", "DocumentId", "DocumentRevision", "Direction");
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.NotSupportedException("Preserve manual payment source evidence.");
}
