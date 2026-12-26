using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

// SQL-only. A confirmed payment books an already approved posting on the payment date.
[DbContext(typeof(TaxoraDb))]
[Migration("20261228100000_PaymentConfirmedVerifications")]
public sealed class PaymentConfirmedVerifications : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        ALTER TABLE "DocumentVerifications" DROP CONSTRAINT "CK_DocumentVerifications_Source";
        ALTER TABLE "DocumentVerifications" ADD CONSTRAINT "CK_DocumentVerifications_Source"
            CHECK ("Source" IN ('admin_manual','agency_manual','agency_posting','learned_placement','payment_confirmed'));
        """);

    protected override void Down(MigrationBuilder m) =>
        throw new NotSupportedException("Preserve registered journal history.");
}
