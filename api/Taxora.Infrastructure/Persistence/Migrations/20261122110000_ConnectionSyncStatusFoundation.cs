using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

// Additive state-tracking migration; no existing customer/report data is altered.
// Only a trusted future server worker may create/transition sync runs.
[DbContext(typeof(TaxoraDb))]
[Migration("20261122110000_ConnectionSyncStatusFoundation")]
public sealed class ConnectionSyncStatusFoundation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            CREATE TABLE "SyncRuns" (
                "Id" uuid NOT NULL PRIMARY KEY,
                "OrganizationId" uuid NOT NULL
                    REFERENCES "Organizations" ("Id") ON DELETE RESTRICT,
                "Provider" character varying(32) NOT NULL,
                "Period" date NOT NULL,
                "Trigger" character varying(32) NOT NULL,
                "State" character varying(32) NOT NULL,
                "FailureCode" character varying(64),
                "CreatedAt" timestamp with time zone NOT NULL,
                "UpdatedAt" timestamp with time zone NOT NULL,
                "FinishedAt" timestamp with time zone,
                CONSTRAINT "CK_SyncRuns_State" CHECK (
                    "State" IN (
                        'queued', 'awaiting_login', 'fetching', 'validating',
                        'completed', 'completed_empty', 'failed'
                    )
                )
            );
            CREATE INDEX "IX_SyncRuns_OrganizationId_UpdatedAt"
                ON "SyncRuns" ("OrganizationId", "UpdatedAt");
            CREATE UNIQUE INDEX "IX_SyncRuns_OrganizationId_Provider_Period"
                ON "SyncRuns" ("OrganizationId", "Provider", "Period")
                WHERE "State" IN ('queued', 'awaiting_login', 'fetching', 'validating');
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // These records form part of the report processing audit history.
        throw new NotSupportedException(
            "SyncRun history must not be deleted by automatic rollback.");
    }
}
