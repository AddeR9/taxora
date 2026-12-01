using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;
namespace Taxora.Api.Migrations;
[DbContext(typeof(TaxoraDb))]
[Migration("20261130234500_BankAiDailyBudget")]
public sealed class BankAiDailyBudget:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
        CREATE TABLE "BankAiDailyBudget" (
            "OrganizationId" uuid NOT NULL,
            "Day" date NOT NULL,
            "Attempts" integer NOT NULL CHECK ("Attempts">0),
            PRIMARY KEY ("OrganizationId","Day")
        );
        """);
    protected override void Down(MigrationBuilder m)=>throw new NotSupportedException("Preserve paid attempt history.");
}
