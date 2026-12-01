using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;
namespace Taxora.Api.Migrations;
[DbContext(typeof(TaxoraDb))]
[Migration("20261130200000_BankAccountIdentity")]
public sealed class BankAccountIdentity : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        ALTER TABLE "BankImportAccounts" ADD COLUMN "BankIdentity" character varying(64) NULL;
        CREATE UNIQUE INDEX "IX_BankImportAccounts_OrganizationId_BankIdentity" ON "BankImportAccounts" ("OrganizationId","BankIdentity");
        """);
    protected override void Down(MigrationBuilder migrationBuilder)=>throw new System.NotSupportedException("Preserve bank account identity.");
}
