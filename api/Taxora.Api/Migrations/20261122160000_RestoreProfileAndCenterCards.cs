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
        // Some existing local databases already have FirstName / LastName
        // from the earlier profile-card branch, but their EF migration history
        // does not contain this migration. Preserve those values and only add
        // columns that are genuinely missing. PostgreSQL emits a notice for
        // existing columns and does not overwrite their data.
        migrationBuilder.Sql(
            """
            ALTER TABLE "Users"
                ADD COLUMN IF NOT EXISTS "FirstName" character varying(80);
            ALTER TABLE "Users"
                ADD COLUMN IF NOT EXISTS "LastName" character varying(80);
            ALTER TABLE "Organizations"
                ADD COLUMN IF NOT EXISTS "SelectedReportingCenterId" character varying(48);
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        throw new NotSupportedException(
            "Profile fields and reporting-center preferences must not be removed automatically.");
    }
}
