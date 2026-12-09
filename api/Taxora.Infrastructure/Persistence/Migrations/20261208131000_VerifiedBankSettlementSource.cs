using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261208131000_VerifiedBankSettlementSource")]
public sealed class VerifiedBankSettlementSource : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE "BankSettlementSources" (
          "OrganizationId" uuid NOT NULL,
          "PaymentId" uuid NOT NULL,
          "Direction" integer NOT NULL,
          "LinkId" uuid NOT NULL,
          "TransactionId" uuid NOT NULL,
          "ReviewVersion" integer NOT NULL,
          CONSTRAINT "PK_BankSettlementSources" PRIMARY KEY ("OrganizationId", "PaymentId"),
          CONSTRAINT "CK_BankSettlementSources_Direction" CHECK ("Direction" = 0),
          CONSTRAINT "CK_BankSettlementSources_Review" CHECK ("ReviewVersion" > 0),
          CONSTRAINT "FK_BankSettlementSources_Payments" FOREIGN KEY ("OrganizationId", "PaymentId", "Direction") REFERENCES "Payments" ("OrganizationId", "Id", "Direction") ON DELETE RESTRICT,
          CONSTRAINT "FK_BankSettlementSources_Links" FOREIGN KEY ("LinkId") REFERENCES "BankDocumentLinks" ("Id") ON DELETE RESTRICT,
          CONSTRAINT "FK_BankSettlementSources_Transactions" FOREIGN KEY ("TransactionId") REFERENCES "BankImportTransactions" ("Id") ON DELETE RESTRICT
        );
        CREATE UNIQUE INDEX "IX_BankSettlementSources_LinkId" ON "BankSettlementSources" ("LinkId");
        CREATE UNIQUE INDEX "IX_BankSettlementSources_TransactionId" ON "BankSettlementSources" ("TransactionId");
        CREATE INDEX "IX_BankSettlementSources_Payment" ON "BankSettlementSources" ("OrganizationId", "PaymentId", "Direction");
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.NotSupportedException("Preserve bank settlement source evidence.");
}
