using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

// SQL-only. Admin can return a bank file the customer must replace; the customer is told why.
// Notifications get a kind for "action needed" so the push text matches.
[DbContext(typeof(TaxoraDb))]
[Migration("20261225100000_BankIntakeReturn")]
public sealed class BankIntakeReturn : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        ALTER TABLE "BankIntakeCases"
            ADD COLUMN "ReturnReason" text
            CHECK ("ReturnReason" IS NULL OR "ReturnReason" IN ('unreadable','wrong_file','incomplete','other'));
        ALTER TABLE "ReviewCompletionPush" DROP CONSTRAINT IF EXISTS "ReviewCompletionPush_Kind_check";
        ALTER TABLE "ReviewCompletionPush" ADD CONSTRAINT "CK_ReviewCompletionPush_Kind"
            CHECK ("Kind" IN ('review_complete','placement_ready','action_needed'));
        """);

    protected override void Down(MigrationBuilder m) =>
        throw new NotSupportedException("Preserve returned bank file history.");
}
