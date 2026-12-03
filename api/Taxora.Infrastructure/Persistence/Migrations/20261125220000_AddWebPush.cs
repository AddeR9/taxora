using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261125220000_AddWebPush")]
public sealed class AddWebPush : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE "DevicePushSubscriptions" (
                "Id" uuid PRIMARY KEY,
                "UserId" uuid NOT NULL REFERENCES "Users" ("Id") ON DELETE CASCADE,
                "EndpointHash" varchar(64) NOT NULL,
                "Endpoint" varchar(2048) NOT NULL,
                "P256dh" varchar(128) NOT NULL,
                "Auth" varchar(64) NOT NULL,
                "CreatedAt" timestamptz NOT NULL
            );
            CREATE UNIQUE INDEX "IX_DevicePushSubscriptions_EndpointHash" ON "DevicePushSubscriptions" ("EndpointHash");
            CREATE INDEX "IX_DevicePushSubscriptions_UserId" ON "DevicePushSubscriptions" ("UserId");
            CREATE TABLE "AgencyReminders" (
                "Id" uuid PRIMARY KEY,
                "AgencyId" uuid NOT NULL,
                "CustomerUserId" uuid NOT NULL,
                "SenderUserId" uuid NOT NULL,
                "CreatedAt" timestamptz NOT NULL
            );
            CREATE INDEX "IX_AgencyReminders_AgencyId_CustomerUserId_CreatedAt"
              ON "AgencyReminders" ("AgencyId", "CustomerUserId", "CreatedAt");
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("AgencyReminders");
        migrationBuilder.DropTable("DevicePushSubscriptions");
    }
}
