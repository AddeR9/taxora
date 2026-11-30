using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;
namespace Taxora.Api.Migrations;
[DbContext(typeof(TaxoraDb))]
[Migration("20261130150000_BankTransactionReview")]
public sealed class BankTransactionReviewMigration : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        CREATE TABLE "BankTransactionReviews" (
            "Id" uuid PRIMARY KEY,
            "TransactionId" uuid NOT NULL REFERENCES "BankImportTransactions" ("Id") ON DELETE RESTRICT,
            "Version" integer NOT NULL,
            "Decision" character varying(16) NOT NULL,
            "Category" character varying(40) NULL,
            "BusinessAmount" numeric(18,2) NULL,
            "ReviewedByUserId" uuid NOT NULL REFERENCES "Users" ("Id") ON DELETE RESTRICT,
            "ReviewedAt" timestamp with time zone NOT NULL,
            CHECK ("Version" > 0 AND "Decision" IN ('business','private','mixed','transfer','settlement','other','unreviewed'))
        );
        CREATE UNIQUE INDEX "IX_BankTransactionReviews_TransactionId_Version" ON "BankTransactionReviews" ("TransactionId","Version");
        CREATE INDEX "IX_BankTransactionReviews_ReviewedByUserId" ON "BankTransactionReviews" ("ReviewedByUserId");
        CREATE TABLE "ManualExpenseDrafts" (
            "Id" uuid PRIMARY KEY,
            "OrganizationId" uuid NOT NULL REFERENCES "Organizations" ("Id") ON DELETE RESTRICT,
            "ExpenseDate" date NOT NULL,
            "Merchant" character varying(160) NOT NULL,
            "Amount" numeric(18,2) NOT NULL,
            "Category" character varying(40) NOT NULL,
            "Payment" character varying(16) NOT NULL,
            "DocumentId" uuid NULL REFERENCES "AccountingDocuments" ("Id") ON DELETE RESTRICT,
            "Note" character varying(500) NULL,
            "CreatedByUserId" uuid NOT NULL REFERENCES "Users" ("Id") ON DELETE RESTRICT,
            "CreatedAt" timestamp with time zone NOT NULL,
            CHECK ("Amount" > 0 AND "Payment" IN ('business','private','cash'))
        );
        CREATE INDEX "IX_ManualExpenseDrafts_OrganizationId_ExpenseDate" ON "ManualExpenseDrafts" ("OrganizationId","ExpenseDate");
        CREATE INDEX "IX_ManualExpenseDrafts_DocumentId" ON "ManualExpenseDrafts" ("DocumentId");
        CREATE INDEX "IX_ManualExpenseDrafts_CreatedByUserId" ON "ManualExpenseDrafts" ("CreatedByUserId");
        """);
    protected override void Down(MigrationBuilder migrationBuilder)=>
        throw new System.NotSupportedException("Preserve bank review history. Use a forward migration.");
}
