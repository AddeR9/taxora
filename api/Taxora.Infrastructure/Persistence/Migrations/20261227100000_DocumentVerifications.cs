using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

// SQL-only. Verifications for completed documents share the journal number series.
// Append-only: a correction is a reversal (Kind 1) and a replacement (Kind 2), never an edit.
[DbContext(typeof(TaxoraDb))]
[Migration("20261227100000_DocumentVerifications")]
public sealed class DocumentVerifications : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        CREATE TABLE "DocumentVerifications" (
          "Id" uuid NOT NULL,
          "OrganizationId" uuid NOT NULL,
          "FiscalYearId" uuid NOT NULL,
          "FiscalYear" integer NOT NULL,
          "Month" integer NOT NULL,
          "PeriodRevision" uuid NOT NULL,
          "RegistrationNumber" bigint NOT NULL DEFAULT 0,
          "Kind" smallint NOT NULL,
          "DocumentId" uuid NOT NULL,
          "DocumentRevision" uuid NOT NULL,
          "OriginalId" uuid,
          "AccountingDate" date NOT NULL,
          "Description" character varying(500) NOT NULL,
          "Reason" character varying(500),
          "Source" text NOT NULL,
          "RegisteredBy" uuid NOT NULL,
          "RegisteredByAgencyId" uuid,
          "RegisteredAt" timestamp with time zone NOT NULL,
          "Total" numeric NOT NULL,
          CONSTRAINT "PK_DocumentVerifications" PRIMARY KEY ("Id"),
          CONSTRAINT "AK_DocumentVerifications_TenantId" UNIQUE ("OrganizationId", "Id"),
          CONSTRAINT "CK_DocumentVerifications_Identity" CHECK ("Id" <> '00000000-0000-0000-0000-000000000000'),
          CONSTRAINT "CK_DocumentVerifications_Kind" CHECK ("Kind" IN (0,1,2) AND ("Kind" = 0) = ("OriginalId" IS NULL)),
          CONSTRAINT "CK_DocumentVerifications_Period" CHECK ("FiscalYear" BETWEEN 1 AND 9999 AND "Month" BETWEEN 1 AND 12
            AND EXTRACT(YEAR FROM "AccountingDate") = "FiscalYear" AND EXTRACT(MONTH FROM "AccountingDate") = "Month"),
          CONSTRAINT "CK_DocumentVerifications_Description" CHECK (length(btrim("Description")) > 0
            AND "Description" = btrim("Description") AND "Description" !~ '[[:cntrl:]]'),
          CONSTRAINT "CK_DocumentVerifications_Reason" CHECK ("Reason" IS NULL OR (length(btrim("Reason")) > 0 AND "Reason" !~ '[[:cntrl:]]')),
          CONSTRAINT "CK_DocumentVerifications_Source" CHECK ("Source" IN ('admin_manual','agency_manual','agency_posting','learned_placement')),
          CONSTRAINT "CK_DocumentVerifications_Total" CHECK ("Total" > 0 AND "Total" <= 9999999999999999.99 AND "Total" = trunc("Total", 2)),
          CONSTRAINT "FK_DocumentVerifications_Periods" FOREIGN KEY ("OrganizationId", "FiscalYearId", "Month", "PeriodRevision")
            REFERENCES "FiscalPeriods" ("OrganizationId", "FiscalYearId", "Month", "OpenRevision") ON DELETE RESTRICT,
          CONSTRAINT "FK_DocumentVerifications_Documents" FOREIGN KEY ("DocumentId") REFERENCES "AccountingDocuments" ("Id") ON DELETE RESTRICT,
          CONSTRAINT "FK_DocumentVerifications_Original" FOREIGN KEY ("OrganizationId", "OriginalId")
            REFERENCES "DocumentVerifications" ("OrganizationId", "Id") ON DELETE RESTRICT,
          CONSTRAINT "FK_DocumentVerifications_RegisteredBy" FOREIGN KEY ("RegisteredBy") REFERENCES "Users" ("Id") ON DELETE RESTRICT
        );
        CREATE UNIQUE INDEX "IX_DocumentVerifications_Registration" ON "DocumentVerifications" ("OrganizationId", "FiscalYearId", "RegistrationNumber");
        CREATE UNIQUE INDEX "UX_DocumentVerifications_Reversal" ON "DocumentVerifications" ("OriginalId") WHERE "Kind" = 1;
        CREATE UNIQUE INDEX "UX_DocumentVerifications_Replacement" ON "DocumentVerifications" ("OriginalId") WHERE "Kind" = 2;
        CREATE INDEX "IX_DocumentVerifications_Document" ON "DocumentVerifications" ("OrganizationId", "DocumentId");
        CREATE INDEX "IX_DocumentVerifications_Period" ON "DocumentVerifications" ("OrganizationId", "FiscalYearId", "Month", "PeriodRevision");

        CREATE TABLE "DocumentVerificationLines" (
          "OrganizationId" uuid NOT NULL,
          "VerificationId" uuid NOT NULL,
          "LineNumber" integer NOT NULL,
          "Account" character varying(4) NOT NULL,
          "Side" integer NOT NULL,
          "Amount" numeric NOT NULL,
          CONSTRAINT "PK_DocumentVerificationLines" PRIMARY KEY ("OrganizationId", "VerificationId", "LineNumber"),
          CONSTRAINT "CK_DocumentVerificationLines_Amount" CHECK ("Amount" > 0 AND "Amount" <= 9999999999999999.99 AND "Amount" = trunc("Amount", 2)),
          CONSTRAINT "CK_DocumentVerificationLines_Side" CHECK ("Side" IN (0, 1)),
          CONSTRAINT "CK_DocumentVerificationLines_Account" CHECK ("Account" ~ '^[1-9][0-9]{3}$'),
          CONSTRAINT "CK_DocumentVerificationLines_Number" CHECK ("LineNumber" BETWEEN 1 AND 1000),
          CONSTRAINT "FK_DocumentVerificationLines_Verifications" FOREIGN KEY ("OrganizationId", "VerificationId")
            REFERENCES "DocumentVerifications" ("OrganizationId", "Id") ON DELETE RESTRICT
        );

        CREATE FUNCTION taxora_document_verification_admit() RETURNS trigger LANGUAGE plpgsql AS $$
        DECLARE y integer; o "DocumentVerifications"%ROWTYPE; d "AccountingDocuments"%ROWTYPE;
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
          IF NEW."Kind" IN (1,2) THEN
            SELECT * INTO o FROM "DocumentVerifications" WHERE "OrganizationId" = NEW."OrganizationId" AND "Id" = NEW."OriginalId" FOR UPDATE;
            IF NOT FOUND OR o."DocumentId" <> NEW."DocumentId" OR o."Kind" NOT IN (0,2) THEN
              RAISE EXCEPTION 'Correction must reference a verification of the same document' USING ERRCODE = '23514';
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
        CREATE TRIGGER "TR_DocumentVerifications_Admit" BEFORE INSERT ON "DocumentVerifications"
          FOR EACH ROW EXECUTE FUNCTION taxora_document_verification_admit();
        CREATE TRIGGER "TR_DocumentVerifications_Immutable" BEFORE UPDATE OR DELETE ON "DocumentVerifications"
          FOR EACH ROW EXECUTE FUNCTION taxora_journal_immutable();
        CREATE TRIGGER "TR_DocumentVerificationLines_Immutable" BEFORE UPDATE OR DELETE ON "DocumentVerificationLines"
          FOR EACH ROW EXECUTE FUNCTION taxora_journal_immutable();
        CREATE TRIGGER "TR_DocumentVerifications_NoTruncate" BEFORE TRUNCATE ON "DocumentVerifications"
          FOR EACH STATEMENT EXECUTE FUNCTION taxora_journal_immutable();
        CREATE TRIGGER "TR_DocumentVerificationLines_NoTruncate" BEFORE TRUNCATE ON "DocumentVerificationLines"
          FOR EACH STATEMENT EXECUTE FUNCTION taxora_journal_immutable();

        -- Checked at commit once all lines exist. A reversal must mirror the original exactly.
        CREATE FUNCTION taxora_document_verification_validate() RETURNS trigger LANGUAGE plpgsql AS $$
        DECLARE v "DocumentVerifications"%ROWTYPE; n bigint; last_line integer; debit numeric; credit numeric;
        BEGIN
          IF TG_TABLE_NAME = 'DocumentVerifications' THEN
            SELECT * INTO STRICT v FROM "DocumentVerifications" WHERE "OrganizationId" = NEW."OrganizationId" AND "Id" = NEW."Id";
          ELSE
            SELECT * INTO STRICT v FROM "DocumentVerifications" WHERE "OrganizationId" = NEW."OrganizationId" AND "Id" = NEW."VerificationId";
          END IF;
          SELECT count(*), max("LineNumber"), COALESCE(sum("Amount") FILTER (WHERE "Side" = 0), 0),
            COALESCE(sum("Amount") FILTER (WHERE "Side" = 1), 0)
          INTO n, last_line, debit, credit FROM "DocumentVerificationLines"
          WHERE "OrganizationId" = v."OrganizationId" AND "VerificationId" = v."Id";
          IF n < 2 OR n <> last_line OR debit <> v."Total" OR credit <> v."Total" THEN
            RAISE EXCEPTION 'Verification lines must be complete and balanced' USING ERRCODE = '23514';
          END IF;
          IF v."Kind" = 1 AND (n <> (SELECT count(*) FROM "DocumentVerificationLines" WHERE "OrganizationId" = v."OrganizationId" AND "VerificationId" = v."OriginalId")
            OR EXISTS (SELECT 1 FROM "DocumentVerificationLines" l JOIN "DocumentVerificationLines" x
                ON x."OrganizationId" = l."OrganizationId" AND x."VerificationId" = v."OriginalId" AND x."LineNumber" = l."LineNumber"
              WHERE l."OrganizationId" = v."OrganizationId" AND l."VerificationId" = v."Id"
                AND (l."Account" <> x."Account" OR l."Amount" <> x."Amount" OR l."Side" <> 1 - x."Side"))) THEN
            RAISE EXCEPTION 'Reversal lines must mirror the original' USING ERRCODE = '23514';
          END IF;
          RETURN NULL;
        END $$;
        CREATE CONSTRAINT TRIGGER "TR_DocumentVerifications_Complete" AFTER INSERT ON "DocumentVerifications"
          DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION taxora_document_verification_validate();
        CREATE CONSTRAINT TRIGGER "TR_DocumentVerificationLines_Complete" AFTER INSERT ON "DocumentVerificationLines"
          DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION taxora_document_verification_validate();

        ALTER TABLE "JournalRegistrationNumbers" DROP CONSTRAINT "CK_JournalRegistrationNumbers_Kind";
        ALTER TABLE "JournalRegistrationNumbers" ADD CONSTRAINT "CK_JournalRegistrationNumbers_Kind" CHECK ("Kind" IN (0,1,2,3,4,5,6));
        CREATE OR REPLACE FUNCTION taxora_journal_number_validate() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          IF (NEW."Kind" = 0 AND NOT EXISTS (SELECT 1 FROM "JournalEntries" j
                WHERE j."OrganizationId" = NEW."OrganizationId" AND j."FiscalYearId" = NEW."FiscalYearId"
                  AND j."RegistrationNumber" = NEW."RegistrationNumber" AND j."Id" = NEW."EntryId"))
             OR (NEW."Kind" = 1 AND NOT EXISTS (SELECT 1 FROM "JournalReversals" r
                WHERE r."OrganizationId" = NEW."OrganizationId" AND r."FiscalYearId" = NEW."FiscalYearId"
                  AND r."RegistrationNumber" = NEW."RegistrationNumber" AND r."Id" = NEW."EntryId"))
             OR (NEW."Kind" = 2 AND NOT EXISTS (SELECT 1 FROM "JournalReplacements" p
                WHERE p."OrganizationId" = NEW."OrganizationId" AND p."FiscalYearId" = NEW."FiscalYearId"
                  AND p."RegistrationNumber" = NEW."RegistrationNumber" AND p."Id" = NEW."EntryId"))
             OR (NEW."Kind" = 3 AND NOT EXISTS (SELECT 1 FROM "TaxiJournalEntries" t
                WHERE t."OrganizationId" = NEW."OrganizationId" AND t."FiscalYearId" = NEW."FiscalYearId"
                  AND t."RegistrationNumber" = NEW."RegistrationNumber" AND t."Id" = NEW."EntryId"))
             OR (NEW."Kind" = 4 AND NOT EXISTS (SELECT 1 FROM "TaxiJournalReversalEntries" t
                WHERE t."OrganizationId" = NEW."OrganizationId" AND t."FiscalYearId" = NEW."FiscalYearId"
                  AND t."RegistrationNumber" = NEW."RegistrationNumber" AND t."Id" = NEW."EntryId"))
             OR (NEW."Kind" = 5 AND NOT EXISTS (SELECT 1 FROM "TaxiJournalReplacementEntries" t
                WHERE t."OrganizationId" = NEW."OrganizationId" AND t."FiscalYearId" = NEW."FiscalYearId"
                  AND t."RegistrationNumber" = NEW."RegistrationNumber" AND t."Id" = NEW."EntryId"))
             OR (NEW."Kind" = 6 AND NOT EXISTS (SELECT 1 FROM "DocumentVerifications" v
                WHERE v."OrganizationId" = NEW."OrganizationId" AND v."FiscalYearId" = NEW."FiscalYearId"
                  AND v."RegistrationNumber" = NEW."RegistrationNumber" AND v."Id" = NEW."EntryId")) THEN
            RAISE EXCEPTION 'Journal number must reference a registered entry' USING ERRCODE = '23514';
          END IF;
          RETURN NULL;
        END $$;
        """);

    protected override void Down(MigrationBuilder m) =>
        throw new NotSupportedException("Preserve registered journal history.");
}
