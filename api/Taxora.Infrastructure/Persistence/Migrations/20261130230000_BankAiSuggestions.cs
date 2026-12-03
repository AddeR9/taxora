using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;
namespace Taxora.Api.Migrations;
[DbContext(typeof(TaxoraDb))]
[Migration("20261130230000_BankAiSuggestions")]
public sealed class BankAiSuggestions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE "BankAiSuggestions" (
          "TransactionId" uuid PRIMARY KEY REFERENCES "BankImportTransactions" ("Id") ON DELETE RESTRICT,
          "Queue" varchar(32) NOT NULL,
          "Category" varchar(40) NULL,
          "Model" varchar(128) NOT NULL,
          "StrategyVersion" integer NOT NULL,
          "AnalyzedAt" timestamp with time zone NOT NULL
        );
        """);
    protected override void Down(MigrationBuilder migrationBuilder) => throw new System.NotSupportedException("Preserve bank AI suggestions.");
}
