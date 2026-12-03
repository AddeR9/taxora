using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;
namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261130130000_BankImportFoundation")]
public sealed class BankImportFoundation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        CREATE TABLE "BankImportAccounts" (
            "Id" uuid PRIMARY KEY,
            "OrganizationId" uuid NOT NULL REFERENCES "Organizations" ("Id") ON DELETE RESTRICT,
            "Label" character varying(80) NOT NULL,
            "NormalizedLabel" character varying(80) NOT NULL,
            "Kind" character varying(16) NOT NULL,
            "CreatedByUserId" uuid NOT NULL REFERENCES "Users" ("Id") ON DELETE RESTRICT,
            "CreatedAt" timestamp with time zone NOT NULL,
            CHECK ("Kind" IN ('business','private','mixed'))
        );
        CREATE UNIQUE INDEX "IX_BankImportAccounts_OrganizationId_NormalizedLabel" ON "BankImportAccounts" ("OrganizationId","NormalizedLabel");
        CREATE INDEX "IX_BankImportAccounts_CreatedByUserId" ON "BankImportAccounts" ("CreatedByUserId");
        CREATE TABLE "BankImportBatches" (
            "Id" uuid PRIMARY KEY,
            "AccountId" uuid NOT NULL REFERENCES "BankImportAccounts" ("Id") ON DELETE RESTRICT,
            "PeriodStart" date NOT NULL,
            "PeriodEnd" date NOT NULL,
            "Fingerprint" character varying(64) NOT NULL,
            "OriginalCsv" text NOT NULL,
            "RowCount" integer NOT NULL,
            "CreatedByUserId" uuid NOT NULL REFERENCES "Users" ("Id") ON DELETE RESTRICT,
            "CreatedAt" timestamp with time zone NOT NULL,
            CHECK ("PeriodStart" <= "PeriodEnd" AND "RowCount" BETWEEN 0 AND 5000)
        );
        CREATE UNIQUE INDEX "IX_BankImportBatches_AccountId_Fingerprint" ON "BankImportBatches" ("AccountId","Fingerprint");
        CREATE INDEX "IX_BankImportBatches_AccountId_PeriodStart_PeriodEnd" ON "BankImportBatches" ("AccountId","PeriodStart","PeriodEnd");
        CREATE INDEX "IX_BankImportBatches_CreatedByUserId" ON "BankImportBatches" ("CreatedByUserId");
        CREATE TABLE "BankImportTransactions" (
            "Id" uuid PRIMARY KEY,
            "BatchId" uuid NOT NULL REFERENCES "BankImportBatches" ("Id") ON DELETE RESTRICT,
            "RowNumber" integer NOT NULL,
            "BookingDate" date NOT NULL,
            "Description" character varying(500) NOT NULL,
            "Amount" numeric(18,2) NOT NULL,
            CHECK ("Amount" <> 0 AND "RowNumber" > 0)
        );
        CREATE UNIQUE INDEX "IX_BankImportTransactions_BatchId_RowNumber" ON "BankImportTransactions" ("BatchId","RowNumber");
        """);
    protected override void Down(MigrationBuilder migrationBuilder)=>
        throw new System.NotSupportedException("Preserve bank import evidence. Use a forward migration.");
}
