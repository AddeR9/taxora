using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

// One-time adoption migration for existing EnsureCreated (v2/v3/v4) databases.
// CREATE IF NOT EXISTS preserves existing data while creating missing tables.
// Do not alter a non-Taxora database or use as a substitute for checking schema drift.
[DbContext(typeof(TaxoraDb))]
[Migration("20261119230000_AdoptExistingTaxoraSchema")]
public sealed class AdoptExistingTaxoraSchema : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            CREATE TABLE IF NOT EXISTS "Users" (
                "Id" uuid NOT NULL PRIMARY KEY,
                "Email" character varying(254) NOT NULL,
                "NormalizedEmail" character varying(254) NOT NULL,
                "GoogleSubject" character varying(255),
                "CreatedAt" timestamp with time zone NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_Users_NormalizedEmail"
                ON "Users" ("NormalizedEmail");
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_Users_GoogleSubject"
                ON "Users" ("GoogleSubject");

            CREATE TABLE IF NOT EXISTS "EmailLoginCodes" (
                "Id" uuid NOT NULL PRIMARY KEY,
                "NormalizedEmail" character varying(254) NOT NULL,
                "CodeHash" character varying(64) NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL,
                "ExpiresAt" timestamp with time zone NOT NULL,
                "Consumed" boolean NOT NULL,
                "FailedAttempts" integer NOT NULL
            );
            CREATE INDEX IF NOT EXISTS "IX_EmailLoginCodes_NormalizedEmail_CreatedAt"
                ON "EmailLoginCodes" ("NormalizedEmail", "CreatedAt");

            CREATE TABLE IF NOT EXISTS "AkarnetConnections" (
                "Id" uuid NOT NULL PRIMARY KEY,
                "UserId" uuid NOT NULL REFERENCES "Users" ("Id") ON DELETE CASCADE,
                "ExternalAccountKey" character varying(200),
                "Status" character varying(32) NOT NULL,
                "SessionSecretReference" character varying(300),
                "SessionVersion" bigint NOT NULL,
                "UpdatedAt" timestamp with time zone NOT NULL,
                "LastAuthenticatedAt" timestamp with time zone,
                "LastExportedAt" timestamp with time zone
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_AkarnetConnections_UserId"
                ON "AkarnetConnections" ("UserId");
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_AkarnetConnections_ExternalAccountKey"
                ON "AkarnetConnections" ("ExternalAccountKey");

            CREATE TABLE IF NOT EXISTS "MonthlyReports" (
                "Id" uuid NOT NULL PRIMARY KEY,
                "UserId" uuid NOT NULL REFERENCES "Users" ("Id") ON DELETE CASCADE,
                "Period" date NOT NULL,
                "Source" character varying(32) NOT NULL,
                "Status" character varying(32) NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_MonthlyReports_UserId_Period_Source"
                ON "MonthlyReports" ("UserId", "Period", "Source");

            CREATE TABLE IF NOT EXISTS "ReportNotices" (
                "Id" uuid NOT NULL PRIMARY KEY,
                "UserId" uuid NOT NULL REFERENCES "Users" ("Id") ON DELETE CASCADE,
                "Message" character varying(400) NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL,
                "ReadAt" timestamp with time zone
            );
            CREATE INDEX IF NOT EXISTS "IX_ReportNotices_UserId_CreatedAt"
                ON "ReportNotices" ("UserId", "CreatedAt");

            CREATE TABLE IF NOT EXISTS "AccountingAgencies" (
                "Id" uuid NOT NULL PRIMARY KEY,
                "Name" character varying(160) NOT NULL,
                "OrganizationNumber" character varying(24) NOT NULL,
                "DirectoryStatus" character varying(32) NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL
            );
            CREATE INDEX IF NOT EXISTS "IX_AccountingAgencies_OrganizationNumber"
                ON "AccountingAgencies" ("OrganizationNumber");
            CREATE INDEX IF NOT EXISTS "IX_AccountingAgencies_DirectoryStatus"
                ON "AccountingAgencies" ("DirectoryStatus");

            CREATE TABLE IF NOT EXISTS "AgencyMembers" (
                "Id" uuid NOT NULL PRIMARY KEY,
                "AgencyId" uuid NOT NULL REFERENCES "AccountingAgencies" ("Id") ON DELETE CASCADE,
                "UserId" uuid NOT NULL REFERENCES "Users" ("Id") ON DELETE CASCADE,
                "Role" character varying(24) NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_AgencyMembers_AgencyId_UserId"
                ON "AgencyMembers" ("AgencyId", "UserId");
            CREATE INDEX IF NOT EXISTS "IX_AgencyMembers_UserId"
                ON "AgencyMembers" ("UserId");

            CREATE TABLE IF NOT EXISTS "AgencyClientLinks" (
                "Id" uuid NOT NULL PRIMARY KEY,
                "CustomerUserId" uuid NOT NULL REFERENCES "Users" ("Id") ON DELETE CASCADE,
                "AgencyId" uuid NULL REFERENCES "AccountingAgencies" ("Id") ON DELETE RESTRICT,
                "InvitedEmailNormalized" character varying(254),
                "Status" character varying(32) NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL,
                "ActivatedAt" timestamp with time zone
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_AgencyClientLinks_CustomerUserId"
                ON "AgencyClientLinks" ("CustomerUserId")
                WHERE "Status" IN ('pending_agency', 'pending_email', 'active');
            CREATE INDEX IF NOT EXISTS "IX_AgencyClientLinks_AgencyId_Status"
                ON "AgencyClientLinks" ("AgencyId", "Status");
            CREATE INDEX IF NOT EXISTS "IX_AgencyClientLinks_InvitedEmailNormalized_Status"
                ON "AgencyClientLinks" ("InvitedEmailNormalized", "Status");
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // This migration also adopts pre-existing databases. A destructive rollback
        // would remove user accounts and reports that predate this migration.
        throw new NotSupportedException(
            "Do not roll back the Taxora adoption migration: it protects pre-existing data.");
    }
}
