using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;
namespace Taxora.Api.Migrations;
[DbContext(typeof(TaxoraDb))]
[Migration("20261130233000_BankAiJobs")]
public sealed class BankAiJobs : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        CREATE TABLE "BankAiJobs" (
            "BatchId" uuid PRIMARY KEY REFERENCES "BankImportBatches" ("Id") ON DELETE CASCADE,
            "State" text NOT NULL CHECK ("State" IN ('queued','processing','done','failed')),
            "UpdatedAt" timestamptz NOT NULL
        );
        """);
    protected override void Down(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""DROP TABLE "BankAiJobs";""");
}
