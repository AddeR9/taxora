using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

// SQL-only. A verification is backed by either a completed document or an approved monthly sales report.
[DbContext(typeof(TaxoraDb))]
[Migration("20261229100000_SalesReportVerifications")]
public sealed class SalesReportVerifications : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        ALTER TABLE "DocumentVerifications"
          ALTER COLUMN "DocumentId" DROP NOT NULL,
          ALTER COLUMN "DocumentRevision" DROP NOT NULL,
          ADD COLUMN "ReportId" uuid,
          ADD COLUMN "ReportRevision" uuid,
          ADD CONSTRAINT "FK_DocumentVerifications_Reports" FOREIGN KEY ("ReportId") REFERENCES "MonthlyReports" ("Id") ON DELETE RESTRICT,
          ADD CONSTRAINT "CK_DocumentVerifications_Target" CHECK (("DocumentId" IS NULL) <> ("ReportId" IS NULL)
            AND ("DocumentId" IS NULL) = ("DocumentRevision" IS NULL) AND ("ReportId" IS NULL) = ("ReportRevision" IS NULL));
        ALTER TABLE "DocumentVerifications" DROP CONSTRAINT "CK_DocumentVerifications_Source";
        ALTER TABLE "DocumentVerifications" ADD CONSTRAINT "CK_DocumentVerifications_Source"
          CHECK ("Source" IN ('admin_manual','agency_manual','agency_posting','learned_placement','payment_confirmed','sales_report')
            AND ("Source" = 'sales_report') = ("ReportId" IS NOT NULL));
        CREATE INDEX "IX_DocumentVerifications_Report" ON "DocumentVerifications" ("OrganizationId", "ReportId");

        CREATE OR REPLACE FUNCTION taxora_document_verification_admit() RETURNS trigger LANGUAGE plpgsql AS $$
        DECLARE y integer; o "DocumentVerifications"%ROWTYPE; d "AccountingDocuments"%ROWTYPE; rpt "MonthlyReports"%ROWTYPE;
        BEGIN
          IF NEW."RegistrationNumber" <> 0 THEN
            RAISE EXCEPTION 'Registration number is assigned by the database' USING ERRCODE = '23514';
          END IF;
          UPDATE "FiscalYears" SET "Year" = "Year" WHERE "OrganizationId" = NEW."OrganizationId" AND "Id" = NEW."FiscalYearId"
            RETURNING "Year" INTO y;
          IF NOT FOUND OR y <> NEW."FiscalYear" THEN
            RAISE EXCEPTION 'Invalid verification year' USING ERRCODE = '23514';
          END IF;
          UPDATE "FiscalPeriods" SET "Revision" = "Revision" WHERE "OrganizationId" = NEW."OrganizationId"
            AND "FiscalYearId" = NEW."FiscalYearId" AND "Month" = NEW."Month" AND "Revision" = NEW."PeriodRevision"
            AND "OpenRevision" = NEW."PeriodRevision" AND "LockedAt" IS NULL;
          IF NOT FOUND THEN
            RAISE EXCEPTION 'Verification period is stale or locked' USING ERRCODE = '23514';
          END IF;
          IF NEW."ReportId" IS NOT NULL THEN
            SELECT * INTO rpt FROM "MonthlyReports" WHERE "Id" = NEW."ReportId" AND "OrganizationId" = NEW."OrganizationId" FOR UPDATE;
            IF NOT FOUND THEN
              RAISE EXCEPTION 'Verification report not found' USING ERRCODE = '23514';
            END IF;
            IF NEW."Kind" IN (0,2) AND (rpt."SalesPostingJson" IS NULL OR rpt."SalesPostingRevision" IS DISTINCT FROM NEW."ReportRevision") THEN
              RAISE EXCEPTION 'Sales must be approved at this revision' USING ERRCODE = '23514';
            END IF;
            IF NEW."Kind" IN (0,2) AND EXISTS (SELECT 1 FROM "TaxiJournalSettlements" t
                WHERE t."OrganizationId" = NEW."OrganizationId" AND t."FiscalYear" = EXTRACT(YEAR FROM rpt."Period")
                  AND t."Month" = EXTRACT(MONTH FROM rpt."Period")) THEN
              RAISE EXCEPTION 'Month income is already recognised in the journal' USING ERRCODE = '23514';
            END IF;
            IF NEW."Kind" = 0 AND EXISTS (SELECT 1 FROM "DocumentVerifications" v
                WHERE v."OrganizationId" = NEW."OrganizationId" AND v."ReportId" = NEW."ReportId" AND v."Kind" IN (0,2)
                  AND NOT EXISTS (SELECT 1 FROM "DocumentVerifications" r WHERE r."OriginalId" = v."Id" AND r."Kind" = 1)) THEN
              RAISE EXCEPTION 'Report already has an active verification' USING ERRCODE = '23514';
            END IF;
          ELSE
            SELECT * INTO d FROM "AccountingDocuments" WHERE "Id" = NEW."DocumentId" AND "OrganizationId" = NEW."OrganizationId" FOR UPDATE;
            IF NOT FOUND THEN
              RAISE EXCEPTION 'Verification document not found' USING ERRCODE = '23514';
            END IF;
            IF NEW."Kind" IN (0,2) AND (d."Revision" <> NEW."DocumentRevision" OR d."Status" <> 'reviewed'
                OR d."PostingJson" IS NULL OR d."ExcludedAt" IS NOT NULL OR d."Currency" IS DISTINCT FROM 'SEK') THEN
              RAISE EXCEPTION 'Document must be completed at this revision' USING ERRCODE = '23514';
            END IF;
            IF NEW."Kind" IN (0,2) AND EXISTS (SELECT 1 FROM "JournalEntries" j
                WHERE j."OrganizationId" = NEW."OrganizationId" AND j."DocumentId" = NEW."DocumentId") THEN
              RAISE EXCEPTION 'Document is already recognised in the journal' USING ERRCODE = '23514';
            END IF;
            IF NEW."Kind" = 0 AND EXISTS (SELECT 1 FROM "DocumentVerifications" v
                WHERE v."OrganizationId" = NEW."OrganizationId" AND v."DocumentId" = NEW."DocumentId" AND v."Kind" IN (0,2)
                  AND NOT EXISTS (SELECT 1 FROM "DocumentVerifications" r WHERE r."OriginalId" = v."Id" AND r."Kind" = 1)) THEN
              RAISE EXCEPTION 'Document already has an active verification' USING ERRCODE = '23514';
            END IF;
          END IF;
          IF NEW."Kind" IN (1,2) THEN
            SELECT * INTO o FROM "DocumentVerifications" WHERE "OrganizationId" = NEW."OrganizationId" AND "Id" = NEW."OriginalId" FOR UPDATE;
            IF NOT FOUND OR o."Kind" NOT IN (0,2) OR o."DocumentId" IS DISTINCT FROM NEW."DocumentId"
                OR o."ReportId" IS DISTINCT FROM NEW."ReportId" THEN
              RAISE EXCEPTION 'Correction must reference a verification of the same source' USING ERRCODE = '23514';
            END IF;
          END IF;
          IF NEW."Kind" = 1 AND (o."FiscalYearId" <> NEW."FiscalYearId" OR NEW."AccountingDate" < o."AccountingDate" OR NEW."Total" <> o."Total") THEN
            RAISE EXCEPTION 'Reversal does not match the original verification' USING ERRCODE = '23514';
          END IF;
          IF NEW."Kind" = 2 AND NOT EXISTS (SELECT 1 FROM "DocumentVerifications" r
              WHERE r."OrganizationId" = NEW."OrganizationId" AND r."OriginalId" = o."Id" AND r."Kind" = 1) THEN
            RAISE EXCEPTION 'Only a reversed verification can be replaced' USING ERRCODE = '23514';
          END IF;
          NEW."RegistrationNumber" := taxora_allocate_journal_number(NEW."OrganizationId", NEW."FiscalYearId", NEW."Id", 6);
          RETURN NEW;
        END $$;
        """);

    protected override void Down(MigrationBuilder m) =>
        throw new NotSupportedException("Preserve registered journal history.");
}
