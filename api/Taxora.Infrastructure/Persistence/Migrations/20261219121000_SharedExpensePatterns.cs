using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261219121000_SharedExpensePatterns")]
public sealed class SharedExpensePatterns : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        CREATE VIEW "ExpensePatternNominations" AS
        SELECT lower(r."Definition"->>'name') AS "Candidate",
               count(DISTINCT r."OrganizationId")::int AS "Companies"
        FROM (
          SELECT DISTINCT ON ("OrganizationId","DocumentId")
              "OrganizationId","DocumentId","ActorRole","ActorId","Definition"
          FROM "ExpenseTypeRevisions" ORDER BY "OrganizationId","DocumentId","Sequence" DESC
        ) r JOIN "AccountingDocuments" d ON d."OrganizationId"=r."OrganizationId" AND d."Id"=r."DocumentId"
        WHERE r."ActorRole"='owner' AND r."Definition" IS NOT NULL AND d."ExcludedAt" IS NULL
          AND d."PostingHintsJson"::text LIKE '%"expenseDiscovery"%'
        GROUP BY lower(r."Definition"->>'name')
        HAVING count(DISTINCT r."OrganizationId")>=2 AND count(DISTINCT r."ActorId")>=2;

        CREATE TABLE "ReviewedExpensePatterns" (
            "Id" uuid PRIMARY KEY,
            "Candidate" varchar(64) NOT NULL,
            "Label" varchar(64) NOT NULL,
            "Phrase" varchar(64) NOT NULL,
            "ReviewedBy" uuid NOT NULL,
            "ReviewedAt" timestamptz NOT NULL DEFAULT now(),
            "RevokedBy" uuid,
            "RevokedAt" timestamptz,
            CHECK (("RevokedBy" IS NULL) = ("RevokedAt" IS NULL))
        );
        CREATE UNIQUE INDEX "UX_ExpensePattern_Phrase" ON "ReviewedExpensePatterns" (lower("Phrase"))
            WHERE "RevokedAt" IS NULL;
        """);
    protected override void Down(MigrationBuilder m) =>
        throw new NotSupportedException("Preserve expense pattern review history.");
}
