using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;
namespace Taxora.Api.Migrations;
[DbContext(typeof(TaxoraDb))]
[Migration("20261130213000_BankDocumentLinks")]
public sealed class BankDocumentLinks : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        CREATE TABLE "BankDocumentLinks" (
          "Id" uuid PRIMARY KEY,
          "TransactionId" uuid NOT NULL REFERENCES "BankImportTransactions" ("Id") ON DELETE RESTRICT,
          "DocumentId" uuid NOT NULL REFERENCES "AccountingDocuments" ("Id") ON DELETE RESTRICT,
          "ReviewVersion" integer NOT NULL,
          "DocumentRevision" uuid NOT NULL,
          "ConfirmedByUserId" uuid NOT NULL REFERENCES "Users" ("Id") ON DELETE RESTRICT,
          "ConfirmedAt" timestamp with time zone NOT NULL,
          "ReleasedByUserId" uuid NULL REFERENCES "Users" ("Id") ON DELETE RESTRICT,
          "ReleasedAt" timestamp with time zone NULL
        );
        CREATE UNIQUE INDEX "IX_BankDocumentLinks_TransactionId" ON "BankDocumentLinks" ("TransactionId") WHERE "ReleasedAt" IS NULL;
        CREATE UNIQUE INDEX "IX_BankDocumentLinks_DocumentId" ON "BankDocumentLinks" ("DocumentId") WHERE "ReleasedAt" IS NULL;
        CREATE INDEX "IX_BankDocumentLinks_ConfirmedByUserId" ON "BankDocumentLinks" ("ConfirmedByUserId");
        CREATE INDEX "IX_BankDocumentLinks_ReleasedByUserId" ON "BankDocumentLinks" ("ReleasedByUserId");
        """);
    protected override void Down(MigrationBuilder migrationBuilder)=>throw new System.NotSupportedException("Preserve bank reconciliation history.");
}
