using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

// Additive-only migration. Existing account binding, sessions and report data are not touched.
[DbContext(typeof(TaxoraDb))]
[Migration("20261122160000_RestoreProfileAndCenterCards")]
public sealed class RestoreProfileAndCenterCards : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "FirstName", table: "Users",
            type: "character varying(80)", maxLength: 80, nullable: true);
        migrationBuilder.AddColumn<string>(
            name: "LastName", table: "Users",
            type: "character varying(80)", maxLength: 80, nullable: true);
        migrationBuilder.AddColumn<string>(
            name: "SelectedReportingCenterId", table: "Organizations",
            type: "character varying(48)", maxLength: 48, nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        throw new NotSupportedException(
            "Profile fields and reporting-center preferences must not be removed automatically.");
    }
}
