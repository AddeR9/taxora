using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

// Only metadata; the original XLS/XLSX is kept on local disk in the dev pilot.
// Real production storage must be private tenant-scoped object storage.
[DbContext(typeof(TaxoraDb))]
[Migration("20261122120000_AkarnetPortalBridgeDocuments")]
public sealed class AkarnetPortalBridgeDocuments : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            CREATE TABLE "SourceDocuments" (
                "Id" uuid NOT NULL PRIMARY KEY,
                "OrganizationId" uuid NOT NULL
                    REFERENCES "Organizations" ("Id") ON DELETE RESTRICT,
                "SyncRunId" uuid NOT NULL
                    REFERENCES "SyncRuns" ("Id") ON DELETE RESTRICT,
                "MonthlyReportId" uuid NOT NULL
                    REFERENCES "MonthlyReports" ("Id") ON DELETE RESTRICT,
                "FileName" character varying(300) NOT NULL,
                "LocalStorageKey" character varying(400) NOT NULL,
                "Sha256" character varying(64) NOT NULL,
                "ByteLength" bigint NOT NULL,
                "ValidationStatus" character varying(32) NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL,
                CONSTRAINT "CK_SourceDocuments_Size" CHECK ("ByteLength" > 0),
                CONSTRAINT "CK_SourceDocuments_Hash" CHECK (length("Sha256") = 64)
            );
            CREATE UNIQUE INDEX "IX_SourceDocuments_SyncRunId"
                ON "SourceDocuments" ("SyncRunId");
            CREATE INDEX "IX_SourceDocuments_OrganizationId_MonthlyReportId"
                ON "SourceDocuments" ("OrganizationId", "MonthlyReportId");
            CREATE INDEX "IX_SourceDocuments_MonthlyReportId"
                ON "SourceDocuments" ("MonthlyReportId");
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        throw new NotSupportedException(
            "Source document metadata must not be removed by automatic rollback.");
    }
}
