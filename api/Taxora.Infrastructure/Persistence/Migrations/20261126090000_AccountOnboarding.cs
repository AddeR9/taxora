using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261126090000_AccountOnboarding")]
public sealed class AccountOnboarding : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>("PhoneNumber", "Users", "character varying(32)", maxLength: 32, nullable: true);
        migrationBuilder.AddColumn<string>("ProfileCompanyName", "Users", "character varying(160)", maxLength: 160, nullable: true);
        migrationBuilder.AddColumn<string>("ProfileOrganizationNumber", "Users", "character varying(24)", maxLength: 24, nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn("PhoneNumber", "Users");
        migrationBuilder.DropColumn("ProfileCompanyName", "Users");
        migrationBuilder.DropColumn("ProfileOrganizationNumber", "Users");
    }
}
