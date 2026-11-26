using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261126140000_AgencyNotifications")]
public sealed class AgencyNotifications : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE "AgencyNoticePreferences" (
                "UserId" uuid PRIMARY KEY REFERENCES "Users" ("Id") ON DELETE CASCADE,
                "Requests" boolean NOT NULL,
                "Reports" boolean NOT NULL,
                "Documents" boolean NOT NULL
            );
            CREATE TABLE "AgencyNotices" (
                "Id" uuid PRIMARY KEY,
                "UserId" uuid NOT NULL REFERENCES "Users" ("Id") ON DELETE CASCADE,
                "LinkId" uuid NOT NULL REFERENCES "AgencyClientLinks" ("Id") ON DELETE CASCADE,
                "SourceId" uuid NOT NULL,
                "Kind" character varying(24) NOT NULL,
                "GroupKey" character varying(128) NOT NULL,
                "Period" date NULL,
                "CreatedAt" timestamp with time zone NOT NULL,
                "ObservedAt" timestamp with time zone NOT NULL,
                "ReadAt" timestamp with time zone NULL,
                "PushHandledAt" timestamp with time zone NULL
            );
            CREATE UNIQUE INDEX "IX_AgencyNotices_UserId_LinkId_Kind_SourceId" ON "AgencyNotices" ("UserId", "LinkId", "Kind", "SourceId");
            CREATE INDEX "IX_AgencyNotices_UserId_GroupKey_ObservedAt" ON "AgencyNotices" ("UserId", "GroupKey", "ObservedAt");
            CREATE INDEX "IX_AgencyNotices_CreatedAt" ON "AgencyNotices" ("CreatedAt");
            CREATE INDEX "IX_AgencyNotices_ObservedAt" ON "AgencyNotices" ("ObservedAt") WHERE "PushHandledAt" IS NULL;
            CREATE INDEX "IX_AgencyNotices_LinkId" ON "AgencyNotices" ("LinkId");
            """);
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("AgencyNotices");
        migrationBuilder.DropTable("AgencyNoticePreferences");
    }
}
