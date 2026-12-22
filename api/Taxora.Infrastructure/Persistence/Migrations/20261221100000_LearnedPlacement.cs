using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

// SQL-only. Knowledge rows are immutable versions with admin-written text only.
// A proposal is a suggestion for one company's document; it never approves or posts.
[DbContext(typeof(TaxoraDb))]
[Migration("20261221100000_LearnedPlacement")]
public sealed class LearnedPlacement : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        CREATE TABLE "PlacementKnowledge" (
            "Id" uuid NOT NULL,
            "Version" integer NOT NULL CHECK ("Version" >= 1),
            "Label" text NOT NULL CHECK (char_length("Label") BETWEEN 3 AND 64),
            "Phrase" text NOT NULL CHECK (char_length("Phrase") BETWEEN 3 AND 90),
            "Category" text NOT NULL,
            "ExpenseAccount" text NOT NULL CHECK ("ExpenseAccount" ~ '^[0-9]{4}$'),
            "Vat" smallint NOT NULL CHECK ("Vat" IN (1,2)),
            "ApprovedBy" uuid NOT NULL,
            "ApprovedAt" timestamptz NOT NULL,
            "RevokedAt" timestamptz,
            -- Internal provenance for superadmin audit. Never exposed to other companies.
            "SourceDocumentId" uuid REFERENCES "AccountingDocuments" ("Id") ON DELETE SET NULL,
            PRIMARY KEY ("Id","Version")
        );
        CREATE INDEX "IX_PlacementKnowledge_Phrase" ON "PlacementKnowledge" (upper("Phrase"));

        CREATE TABLE "PlacementProposals" (
            "Id" uuid PRIMARY KEY,
            "DocumentId" uuid NOT NULL REFERENCES "AccountingDocuments" ("Id") ON DELETE CASCADE,
            "OrganizationId" uuid NOT NULL REFERENCES "Organizations" ("Id") ON DELETE CASCADE,
            "DocumentRevision" uuid NOT NULL,
            "KnowledgeId" uuid NOT NULL,
            "KnowledgeVersion" integer NOT NULL,
            "Source" text NOT NULL CHECK ("Source" IN ('admin','knowledge')),
            "PolicyVersion" text NOT NULL,
            "State" text NOT NULL CHECK ("State" IN ('proposed','needs_payment_answer','accepted','rejected','superseded')),
            "Category" text NOT NULL,
            "ExpenseAccount" text NOT NULL,
            "DeductibleVat" numeric(18,2) NOT NULL CHECK ("DeductibleVat" >= 0),
            "PaymentAccount" text,
            "CreatedBy" uuid,
            "CreatedAt" timestamptz NOT NULL,
            "DecidedBy" uuid,
            "DecidedAt" timestamptz,
            FOREIGN KEY ("KnowledgeId","KnowledgeVersion") REFERENCES "PlacementKnowledge" ("Id","Version"),
            CHECK (("State" IN ('accepted','rejected')) = ("DecidedAt" IS NOT NULL)),
            CHECK ("State" NOT IN ('proposed','accepted') OR "PaymentAccount" IS NOT NULL),
            CHECK ("State" <> 'needs_payment_answer' OR "PaymentAccount" IS NULL)
        );
        CREATE UNIQUE INDEX "UX_PlacementProposals_Open" ON "PlacementProposals" ("DocumentId")
            WHERE "State" IN ('proposed','needs_payment_answer');
        CREATE INDEX "IX_PlacementProposals_Organization" ON "PlacementProposals" ("OrganizationId","State");
        CREATE INDEX "IX_PlacementProposals_Knowledge" ON "PlacementProposals" ("KnowledgeId","State");
        """);

    protected override void Down(MigrationBuilder m) =>
        throw new NotSupportedException("Preserve learned placement history.");
}
