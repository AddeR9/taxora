using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261125230000_ScopeAgencyReminders")]
public sealed class ScopeAgencyReminders : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>("OrganizationId", "AgencyReminders", "uuid", nullable: true);
        migrationBuilder.AddColumn<DateOnly>("Period", "AgencyReminders", "date", nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>("AcceptedAt", "AgencyReminders", "timestamp with time zone", nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn("OrganizationId", "AgencyReminders");
        migrationBuilder.DropColumn("Period", "AgencyReminders");
        migrationBuilder.DropColumn("AcceptedAt", "AgencyReminders");
    }
}
