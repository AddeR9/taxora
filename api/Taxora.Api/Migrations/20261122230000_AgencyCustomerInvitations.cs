using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

// Keep legacy active links untouched; invitations do not yet belong to a taxi company.
[DbContext(typeof(TaxoraDb))]
[Migration("20261122230000_AgencyCustomerInvitations")]
public sealed class AgencyCustomerInvitations : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER TABLE "AgencyClientLinks"
                ALTER COLUMN "CustomerUserId" DROP NOT NULL;
            ALTER TABLE "AgencyClientLinks"
                ADD COLUMN IF NOT EXISTS "InvitedCustomerEmailNormalized" character varying(254);
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_AgencyClientLinks_InvitedCustomerEmailNormalized"
                ON "AgencyClientLinks" ("InvitedCustomerEmailNormalized")
                WHERE "Status" = 'pending_customer';
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        throw new NotSupportedException(
            "Pending customer invitations must be resolved before reversing this migration.");
    }
}
