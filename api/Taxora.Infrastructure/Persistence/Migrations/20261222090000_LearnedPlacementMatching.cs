using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

// SQL-only. Phrase vectors come from admin-written text. An attempt records why a document
// was not placed automatically, so it can be routed to admin for that exact revision.
[DbContext(typeof(TaxoraDb))]
[Migration("20261222090000_LearnedPlacementMatching")]
public sealed class LearnedPlacementMatching : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        ALTER TABLE "PlacementKnowledge"
            ADD COLUMN "Space" text,
            ADD COLUMN "Vector" real[],
            ADD CONSTRAINT "CK_PlacementKnowledge_Vector" CHECK (("Space" IS NULL) = ("Vector" IS NULL));

        CREATE TABLE "PlacementAttempts" (
            "DocumentId" uuid PRIMARY KEY REFERENCES "AccountingDocuments" ("Id") ON DELETE CASCADE,
            "OrganizationId" uuid NOT NULL REFERENCES "Organizations" ("Id") ON DELETE CASCADE,
            "DocumentRevision" uuid NOT NULL,
            "PolicyVersion" text NOT NULL,
            "Reasons" text[] NOT NULL CHECK (cardinality("Reasons") > 0),
            "AttemptedAt" timestamptz NOT NULL
        );
        """);

    protected override void Down(MigrationBuilder m) =>
        throw new NotSupportedException("Preserve learned placement history.");
}
