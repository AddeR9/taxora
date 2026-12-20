using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

// SQL-only measurement table. One snapshot per document from its first analysis.
// It stores no supplier, file name or free text, and nothing in it grants posting.
[DbContext(typeof(TaxoraDb))]
[Migration("20261220130000_AutoPostingShadow")]
public sealed class AutoPostingShadow : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        CREATE TABLE "AutoPostingShadow" (
            "DocumentId" uuid PRIMARY KEY REFERENCES "AccountingDocuments" ("Id") ON DELETE CASCADE,
            "OrganizationId" uuid NOT NULL REFERENCES "Organizations" ("Id") ON DELETE CASCADE,
            "DocumentRevision" uuid NOT NULL,
            "PolicyVersion" text NOT NULL,
            "WouldPost" boolean NOT NULL,
            "RiskClass" text NOT NULL,
            "Reasons" text[] NOT NULL,
            "Kind" text,
            "Currency" text,
            "GrossAmount" numeric,
            "VatAmount" numeric,
            "Period" date,
            "ExpenseAccount" text,
            "ModelName" text,
            "EvaluatedAt" timestamptz NOT NULL DEFAULT now(),
            CHECK (NOT "WouldPost" OR cardinality("Reasons") = 0)
        );
        CREATE INDEX "IX_AutoPostingShadow_Class" ON "AutoPostingShadow" ("RiskClass","WouldPost");
        """);

    protected override void Down(MigrationBuilder m) =>
        throw new NotSupportedException("Preserve shadow measurement history.");
}
