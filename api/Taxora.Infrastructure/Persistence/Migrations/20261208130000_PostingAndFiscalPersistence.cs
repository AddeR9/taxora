using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261208130000_PostingAndFiscalPersistence")]
public sealed class PostingAndFiscalPersistence : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE "AccountingEvents" ADD CONSTRAINT "AK_AccountingEvents_TenantId" UNIQUE ("OrganizationId", "Id");
        CREATE TABLE "FiscalYears" (
          "Id" uuid NOT NULL,
          "OrganizationId" uuid NOT NULL,
          "Year" integer NOT NULL,
          CONSTRAINT "PK_FiscalYears" PRIMARY KEY ("Id"),
          CONSTRAINT "AK_FiscalYears_TenantId" UNIQUE ("OrganizationId", "Id"),
          CONSTRAINT "CK_FiscalYears_Year" CHECK ("Year" BETWEEN 1 AND 9999),
          CONSTRAINT "CK_FiscalYears_Identity" CHECK ("Id" <> '00000000-0000-0000-0000-000000000000'),
          CONSTRAINT "FK_FiscalYears_Organizations" FOREIGN KEY ("OrganizationId") REFERENCES "Organizations" ("Id") ON DELETE RESTRICT
        );
        CREATE UNIQUE INDEX "IX_FiscalYears_OrganizationId_Year" ON "FiscalYears" ("OrganizationId", "Year");
        CREATE TABLE "FiscalPeriods" (
          "OrganizationId" uuid NOT NULL,
          "FiscalYearId" uuid NOT NULL,
          "Month" integer NOT NULL,
          "OpenRevision" uuid NOT NULL,
          "Revision" uuid NOT NULL,
          "LockedBy" uuid NULL,
          "LockedAt" timestamp with time zone NULL,
          CONSTRAINT "PK_FiscalPeriods" PRIMARY KEY ("OrganizationId", "FiscalYearId", "Month"),
          CONSTRAINT "AK_FiscalPeriods_OpenRevision" UNIQUE ("OrganizationId", "FiscalYearId", "Month", "OpenRevision"),
          CONSTRAINT "CK_FiscalPeriods_Month" CHECK ("Month" BETWEEN 1 AND 12),
          CONSTRAINT "CK_FiscalPeriods_Revisions" CHECK ("OpenRevision" <> '00000000-0000-0000-0000-000000000000' AND "Revision" <> '00000000-0000-0000-0000-000000000000'),
          CONSTRAINT "CK_FiscalPeriods_Lock" CHECK (("LockedBy" IS NULL AND "LockedAt" IS NULL AND "Revision" = "OpenRevision") OR ("LockedBy" IS NOT NULL AND "LockedAt" IS NOT NULL AND "Revision" <> "OpenRevision")),
          CONSTRAINT "FK_FiscalPeriods_FiscalYears" FOREIGN KEY ("OrganizationId", "FiscalYearId") REFERENCES "FiscalYears" ("OrganizationId", "Id") ON DELETE RESTRICT,
          CONSTRAINT "FK_FiscalPeriods_LockedBy" FOREIGN KEY ("LockedBy") REFERENCES "Users" ("Id") ON DELETE RESTRICT
        );
        CREATE INDEX "IX_FiscalPeriods_LockedBy" ON "FiscalPeriods" ("LockedBy");
        CREATE TABLE "PostingProposals" (
          "Id" uuid NOT NULL,
          "OrganizationId" uuid NOT NULL,
          "EventId" uuid NOT NULL,
          "FiscalYearId" uuid NOT NULL,
          "Month" integer NOT NULL,
          "PeriodRevision" uuid NOT NULL,
          "AccountingDate" date NOT NULL,
          "RuleVersion" character varying(100) NOT NULL,
          "ConfirmedBy" uuid NOT NULL,
          "ConfirmedAt" timestamp with time zone NOT NULL,
          CONSTRAINT "PK_PostingProposals" PRIMARY KEY ("Id"),
          CONSTRAINT "AK_PostingProposals_TenantId" UNIQUE ("OrganizationId", "Id"),
          CONSTRAINT "CK_PostingProposals_Identity" CHECK ("Id" <> '00000000-0000-0000-0000-000000000000'),
          CONSTRAINT "CK_PostingProposals_Date" CHECK ("AccountingDate" > DATE '0001-01-01'),
          CONSTRAINT "CK_PostingProposals_RuleVersion" CHECK (length(btrim("RuleVersion")) > 0 AND "RuleVersion" = btrim("RuleVersion")),
          CONSTRAINT "FK_PostingProposals_Events" FOREIGN KEY ("OrganizationId", "EventId") REFERENCES "AccountingEvents" ("OrganizationId", "Id") ON DELETE RESTRICT,
          CONSTRAINT "FK_PostingProposals_Periods" FOREIGN KEY ("OrganizationId", "FiscalYearId", "Month", "PeriodRevision") REFERENCES "FiscalPeriods" ("OrganizationId", "FiscalYearId", "Month", "OpenRevision") ON DELETE RESTRICT,
          CONSTRAINT "FK_PostingProposals_ConfirmedBy" FOREIGN KEY ("ConfirmedBy") REFERENCES "Users" ("Id") ON DELETE RESTRICT
        );
        CREATE UNIQUE INDEX "IX_PostingProposals_OrganizationId_EventId" ON "PostingProposals" ("OrganizationId", "EventId");
        CREATE INDEX "IX_PostingProposals_Period" ON "PostingProposals" ("OrganizationId", "FiscalYearId", "Month", "PeriodRevision");
        CREATE INDEX "IX_PostingProposals_ConfirmedBy" ON "PostingProposals" ("ConfirmedBy");
        CREATE TABLE "PostingProposalLines" (
          "OrganizationId" uuid NOT NULL,
          "PostingId" uuid NOT NULL,
          "LineNumber" integer NOT NULL,
          "Account" character varying(4) NOT NULL,
          "Side" integer NOT NULL,
          "Amount" numeric NOT NULL,
          CONSTRAINT "PK_PostingProposalLines" PRIMARY KEY ("OrganizationId", "PostingId", "LineNumber"),
          CONSTRAINT "CK_PostingProposalLines_Amount" CHECK ("Amount" > 0 AND "Amount" <= 9999999999999999.99 AND "Amount" = trunc("Amount", 2)),
          CONSTRAINT "CK_PostingProposalLines_Side" CHECK ("Side" IN (0, 1)),
          CONSTRAINT "CK_PostingProposalLines_Account" CHECK ("Account" ~ '^[1-9][0-9]{3}$'),
          CONSTRAINT "CK_PostingProposalLines_Number" CHECK ("LineNumber" BETWEEN 1 AND 1000),
          CONSTRAINT "FK_PostingProposalLines_Proposals" FOREIGN KEY ("OrganizationId", "PostingId") REFERENCES "PostingProposals" ("OrganizationId", "Id") ON DELETE RESTRICT
        );
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.NotSupportedException("Preserve posting proposals and fiscal period audit history.");
}
