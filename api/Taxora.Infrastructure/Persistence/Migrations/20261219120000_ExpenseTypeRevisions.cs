using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

// SQL-only event history. Local decisions are scoped to a single source, even after a rename.
[DbContext(typeof(TaxoraDb))]
[Migration("20261219120000_ExpenseTypeRevisions")]
public sealed class ExpenseTypeRevisions : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        CREATE TABLE "ExpenseTypeRevisions" (
            "Sequence" bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
            "OrganizationId" uuid NOT NULL REFERENCES "Organizations" ("Id") ON DELETE CASCADE,
            "DocumentId" uuid NOT NULL REFERENCES "AccountingDocuments" ("Id") ON DELETE CASCADE,
            "Revision" uuid NOT NULL UNIQUE,
            "PreviousRevision" uuid NOT NULL UNIQUE,
            "ActorId" uuid NOT NULL,
            "ActorRole" text NOT NULL CHECK ("ActorRole" IN ('admin','owner')),
            "ChangedAt" timestamptz NOT NULL DEFAULT now(),
            "TypeId" uuid,
            "Definition" jsonb,
            "Description" varchar(90),
            "Space" text,
            "Vector" real[],
            CHECK (("TypeId" IS NULL) = ("Definition" IS NULL)),
            CHECK ("Vector" IS NULL OR cardinality("Vector") = 256)
        );
        CREATE INDEX "IX_ExpenseTypeRevisions_Org_Doc_Seq"
          ON "ExpenseTypeRevisions" ("OrganizationId","DocumentId","Sequence" DESC);
        """);

    protected override void Down(MigrationBuilder m) =>
        throw new NotSupportedException("Preserve expense type revision history.");
}
