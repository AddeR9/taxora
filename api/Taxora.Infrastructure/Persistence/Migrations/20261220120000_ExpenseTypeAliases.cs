using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261220120000_ExpenseTypeAliases")]
public sealed class ExpenseTypeAliases : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        CREATE TABLE "ExpenseTypeAliases" (
            "Id" uuid PRIMARY KEY,
            "OrganizationId" uuid NOT NULL REFERENCES "Organizations" ("Id") ON DELETE CASCADE,
            "Alias" uuid NOT NULL,
            "Target" uuid NOT NULL,
            "Actor" uuid NOT NULL,
            "CreatedAt" timestamptz NOT NULL DEFAULT now(),
            "RevokedBy" uuid,
            "RevokedAt" timestamptz,
            CHECK ("Alias"<>"Target"),
            CHECK (("RevokedAt" IS NULL)=("RevokedBy" IS NULL))
        );
        CREATE UNIQUE INDEX "UX_ActiveExpenseAlias" ON "ExpenseTypeAliases" ("OrganizationId","Alias")
            WHERE "RevokedAt" IS NULL;
        CREATE VIEW "CurrentExpenseExamples" AS
            SELECT latest.*
            FROM (
                SELECT DISTINCT ON ("OrganizationId","DocumentId") *
                FROM "ExpenseTypeRevisions" ORDER BY "OrganizationId","DocumentId","Sequence" DESC
            ) latest
            JOIN "AccountingDocuments" d ON d."OrganizationId"=latest."OrganizationId" AND d."Id"=latest."DocumentId"
            WHERE latest."TypeId" IS NOT NULL AND d."ExcludedAt" IS NULL
              AND d."PostingHintsJson"::jsonb -> 'expenseDiscovery' IS NOT NULL;
        """);
    protected override void Down(MigrationBuilder m) => throw new NotSupportedException("Preserve alias history.");
}
