using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

// SQL-only. A company's answer to "how was this paid" is asked once per payment method and
// never shared with other companies. Push rows get a kind so a waiting approval has its own text.
[DbContext(typeof(TaxoraDb))]
[Migration("20261222120000_LearnedPlacementCustomer")]
public sealed class LearnedPlacementCustomer : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        CREATE TABLE "PlacementPaymentAnswers" (
            "OrganizationId" uuid NOT NULL REFERENCES "Organizations" ("Id") ON DELETE CASCADE,
            "PaymentEvidence" text NOT NULL CHECK ("PaymentEvidence" IN ('card','cash','bank_transfer')),
            "PaymentAccount" text NOT NULL CHECK ("PaymentAccount" IN ('1930','1910','2018')),
            "AnsweredBy" uuid NOT NULL,
            "AnsweredAt" timestamptz NOT NULL,
            PRIMARY KEY ("OrganizationId","PaymentEvidence")
        );
        ALTER TABLE "ReviewCompletionPush"
            ADD COLUMN "Kind" text NOT NULL DEFAULT 'review_complete'
            CHECK ("Kind" IN ('review_complete','placement_ready'));
        """);

    protected override void Down(MigrationBuilder m) =>
        throw new NotSupportedException("Preserve learned placement history.");
}
