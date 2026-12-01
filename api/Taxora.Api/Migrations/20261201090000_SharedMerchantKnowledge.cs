using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;
[DbContext(typeof(TaxoraDb))]
[Migration("20261201090000_SharedMerchantKnowledge")]
public sealed class SharedMerchantKnowledge : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        CREATE TABLE "SharedMerchantVersions" (
            "Alias" varchar(80) NOT NULL,
            "Category" varchar(40) NOT NULL,
            "Version" integer NOT NULL CHECK ("Version">0),
            "Active" boolean NOT NULL,
            "ActorId" uuid NOT NULL,
            "CreatedAt" timestamptz NOT NULL DEFAULT now(),
            PRIMARY KEY ("Alias","Version")
        );
        """);
    protected override void Down(MigrationBuilder m) => throw new NotSupportedException("Preserve shared rule audit history.");
}
