using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

// SQL-only. An agency may suggest general knowledge; only a Taxora superadmin turns it into knowledge.
[DbContext(typeof(TaxoraDb))]
[Migration("20261226100000_PlacementSuggestions")]
public sealed class PlacementSuggestions : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        CREATE TABLE "PlacementSuggestions" (
            "Id" uuid PRIMARY KEY,
            "AgencyId" uuid NOT NULL REFERENCES "AccountingAgencies" ("Id") ON DELETE CASCADE,
            "DocumentId" uuid REFERENCES "AccountingDocuments" ("Id") ON DELETE SET NULL,
            "Label" text NOT NULL CHECK (char_length("Label") BETWEEN 3 AND 64),
            "Phrase" text NOT NULL CHECK (char_length("Phrase") BETWEEN 3 AND 90),
            "Category" text NOT NULL,
            "ExpenseAccount" text NOT NULL CHECK ("ExpenseAccount" ~ '^[0-9]{4}$'),
            "Vat" smallint NOT NULL CHECK ("Vat" IN (1,2)),
            "SuggestedBy" uuid NOT NULL,
            "SuggestedAt" timestamptz NOT NULL,
            "State" text NOT NULL CHECK ("State" IN ('pending','approved','rejected')),
            "DecidedBy" uuid,
            "DecidedAt" timestamptz,
            "KnowledgeId" uuid,
            CHECK (("State" = 'pending') = ("DecidedAt" IS NULL)),
            CHECK ("State" <> 'approved' OR "KnowledgeId" IS NOT NULL)
        );
        CREATE INDEX "IX_PlacementSuggestions_State" ON "PlacementSuggestions" ("State","SuggestedAt");
        """);

    protected override void Down(MigrationBuilder m) =>
        throw new NotSupportedException("Preserve learned placement history.");
}
