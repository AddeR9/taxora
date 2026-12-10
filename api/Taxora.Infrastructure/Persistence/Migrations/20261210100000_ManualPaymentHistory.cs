using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261210100000_ManualPaymentHistory")]
public sealed class ManualPaymentHistory : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP INDEX "IX_ManualPaymentSources_OrganizationId_DocumentId";
        CREATE INDEX "IX_ManualPaymentSources_OrganizationId_DocumentId" ON "ManualPaymentSources" ("OrganizationId", "DocumentId");
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.NotSupportedException("Preserve manual payment source history.");
}
