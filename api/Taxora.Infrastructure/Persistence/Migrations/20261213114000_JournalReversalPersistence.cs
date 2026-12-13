using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261213114000_JournalReversalPersistence")]
public sealed class JournalReversalPersistence : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE "JournalReversals" (
          "Id" uuid NOT NULL,
          "OrganizationId" uuid NOT NULL,
          "OriginalEntryId" uuid NOT NULL,
          "OriginalFiscalYearId" uuid NOT NULL,
          "OriginalRegistrationNumber" bigint NOT NULL,
          "FiscalYearId" uuid NOT NULL,
          "FiscalYear" integer NOT NULL,
          "Month" integer NOT NULL,
          "PeriodRevision" uuid NOT NULL,
          "RegistrationNumber" bigint NOT NULL DEFAULT 0,
          "AccountingDate" date NOT NULL,
          "Reason" character varying(500) NOT NULL,
          "RegisteredBy" uuid NOT NULL,
          "RegisteredAt" timestamp with time zone NOT NULL,
          "TotalDebit" numeric NOT NULL,
          "TotalCredit" numeric NOT NULL,
          CONSTRAINT "PK_JournalReversals" PRIMARY KEY ("Id"),
          CONSTRAINT "AK_JournalReversals_TenantId" UNIQUE ("OrganizationId", "Id"),
          CONSTRAINT "CK_JournalReversals_Identity" CHECK ("Id" <> '00000000-0000-0000-0000-000000000000' AND "Id" <> "OriginalEntryId"),
          CONSTRAINT "CK_JournalReversals_Number" CHECK ("OriginalRegistrationNumber" > 0 AND "RegistrationNumber" > "OriginalRegistrationNumber"),
          CONSTRAINT "CK_JournalReversals_Period" CHECK ("FiscalYearId" = "OriginalFiscalYearId" AND "FiscalYear" BETWEEN 1 AND 9999 AND "Month" BETWEEN 1 AND 12 AND EXTRACT(YEAR FROM "AccountingDate") = "FiscalYear" AND EXTRACT(MONTH FROM "AccountingDate") = "Month"),
          CONSTRAINT "CK_JournalReversals_Date" CHECK ("AccountingDate" > DATE '0001-01-01'),
          CONSTRAINT "CK_JournalReversals_Reason" CHECK (length(btrim("Reason")) > 0 AND "Reason" = btrim("Reason") AND "Reason" !~ '[[:cntrl:]]'),
          CONSTRAINT "CK_JournalReversals_Totals" CHECK ("TotalDebit" > 0 AND "TotalDebit" <= 9999999999999999.99 AND "TotalDebit" = trunc("TotalDebit", 2) AND "TotalDebit" = "TotalCredit"),
          CONSTRAINT "FK_JournalReversals_Original" FOREIGN KEY ("OrganizationId", "OriginalEntryId") REFERENCES "JournalEntries" ("OrganizationId", "Id") ON DELETE RESTRICT,
          CONSTRAINT "FK_JournalReversals_Period" FOREIGN KEY ("OrganizationId", "FiscalYearId", "Month", "PeriodRevision") REFERENCES "FiscalPeriods" ("OrganizationId", "FiscalYearId", "Month", "OpenRevision") ON DELETE RESTRICT,
          CONSTRAINT "FK_JournalReversals_RegisteredBy" FOREIGN KEY ("RegisteredBy") REFERENCES "Users" ("Id") ON DELETE RESTRICT
        );
        CREATE UNIQUE INDEX "IX_JournalReversals_Registration" ON "JournalReversals" ("OrganizationId", "FiscalYearId", "RegistrationNumber");
        CREATE UNIQUE INDEX "IX_JournalReversals_OrganizationId_OriginalEntryId" ON "JournalReversals" ("OrganizationId", "OriginalEntryId");
        CREATE INDEX "IX_JournalReversals_Period" ON "JournalReversals" ("OrganizationId", "FiscalYearId", "Month", "PeriodRevision");
        CREATE INDEX "IX_JournalReversals_RegisteredBy" ON "JournalReversals" ("RegisteredBy");
        CREATE TABLE "JournalReversalLines" (
          "OrganizationId" uuid NOT NULL,
          "JournalReversalId" uuid NOT NULL,
          "LineNumber" integer NOT NULL,
          "Account" character varying(4) NOT NULL,
          "Side" integer NOT NULL,
          "Amount" numeric NOT NULL,
          CONSTRAINT "PK_JournalReversalLines" PRIMARY KEY ("OrganizationId", "JournalReversalId", "LineNumber"),
          CONSTRAINT "CK_JournalReversalLines_Amount" CHECK ("Amount" > 0 AND "Amount" <= 9999999999999999.99 AND "Amount" = trunc("Amount", 2)),
          CONSTRAINT "CK_JournalReversalLines_Side" CHECK ("Side" IN (0, 1)),
          CONSTRAINT "CK_JournalReversalLines_Account" CHECK ("Account" ~ '^[1-9][0-9]{3}$'),
          CONSTRAINT "CK_JournalReversalLines_Number" CHECK ("LineNumber" BETWEEN 1 AND 1000),
          CONSTRAINT "FK_JournalReversalLines_Reversal" FOREIGN KEY ("OrganizationId", "JournalReversalId") REFERENCES "JournalReversals" ("OrganizationId", "Id") ON DELETE RESTRICT
        );

        -- Internal database-only registry; both journal kinds reserve their
        -- numbers in the same transaction. Preserve any pre-existing numbers.
        CREATE TABLE "JournalRegistrationNumbers" (
          "OrganizationId" uuid NOT NULL,
          "FiscalYearId" uuid NOT NULL,
          "RegistrationNumber" bigint NOT NULL CHECK ("RegistrationNumber" > 0),
          "EntryId" uuid NOT NULL UNIQUE,
          "Kind" integer NOT NULL CHECK ("Kind" IN (0, 1)),
          CONSTRAINT "PK_JournalRegistrationNumbers" PRIMARY KEY ("OrganizationId", "FiscalYearId", "RegistrationNumber"),
          CONSTRAINT "FK_JournalRegistrationNumbers_Years" FOREIGN KEY ("OrganizationId", "FiscalYearId")
            REFERENCES "FiscalYears" ("OrganizationId", "Id") ON DELETE RESTRICT
        );
        INSERT INTO "JournalRegistrationNumbers" ("OrganizationId","FiscalYearId","RegistrationNumber","EntryId","Kind")
          SELECT "OrganizationId","FiscalYearId","RegistrationNumber","Id",0 FROM "JournalEntries";
        CREATE TRIGGER "TR_JournalRegistrationNumbers_Immutable" BEFORE UPDATE OR DELETE ON "JournalRegistrationNumbers"
          FOR EACH ROW EXECUTE FUNCTION taxora_journal_immutable();
        CREATE TRIGGER "TR_JournalRegistrationNumbers_NoTruncate" BEFORE TRUNCATE ON "JournalRegistrationNumbers"
          FOR EACH STATEMENT EXECUTE FUNCTION taxora_journal_immutable();

        -- Callers hold the fiscal-year write lock before calling. The registry
        -- enforces cross-kind uniqueness even if a future caller forgets the lock.
        -- A reserved number must belong to a real committed entry. Reject
        -- orphan reservations even if the internal table is written directly.
        CREATE FUNCTION taxora_journal_number_validate() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          IF (NEW."Kind" = 0 AND NOT EXISTS (SELECT 1 FROM "JournalEntries" j
                WHERE j."OrganizationId" = NEW."OrganizationId" AND j."FiscalYearId" = NEW."FiscalYearId"
                  AND j."RegistrationNumber" = NEW."RegistrationNumber" AND j."Id" = NEW."EntryId"))
             OR (NEW."Kind" = 1 AND NOT EXISTS (SELECT 1 FROM "JournalReversals" r
                WHERE r."OrganizationId" = NEW."OrganizationId" AND r."FiscalYearId" = NEW."FiscalYearId"
                  AND r."RegistrationNumber" = NEW."RegistrationNumber" AND r."Id" = NEW."EntryId")) THEN
            RAISE EXCEPTION 'Journal number must reference a registered entry' USING ERRCODE = '23514';
          END IF;
          RETURN NULL;
        END $$;
        CREATE CONSTRAINT TRIGGER "TR_JournalRegistrationNumbers_Complete" AFTER INSERT ON "JournalRegistrationNumbers"
          DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION taxora_journal_number_validate();

        CREATE FUNCTION taxora_allocate_journal_number(org uuid, yr uuid, entry_id uuid, kind integer)
        RETURNS bigint LANGUAGE plpgsql AS $$
        DECLARE next_number bigint;
        BEGIN
          SELECT COALESCE(MAX("RegistrationNumber"),0)+1 INTO next_number FROM "JournalRegistrationNumbers"
            WHERE "OrganizationId" = org AND "FiscalYearId" = yr;
          INSERT INTO "JournalRegistrationNumbers" ("OrganizationId","FiscalYearId","RegistrationNumber","EntryId","Kind")
            VALUES (org,yr,next_number,entry_id,kind);
          RETURN next_number;
        END $$;
        CREATE OR REPLACE FUNCTION taxora_journal_admit() RETURNS trigger LANGUAGE plpgsql AS $$
        DECLARE
          p "PostingProposals"%ROWTYPE;
          e "AccountingEvents"%ROWTYPE;
          y integer;
        BEGIN
          IF NEW."RegistrationNumber" <> 0 THEN
            RAISE EXCEPTION 'Registration number is assigned by the database' USING ERRCODE = '23514';
          END IF;
          UPDATE "FiscalYears" SET "Year" = "Year"
            WHERE "OrganizationId" = NEW."OrganizationId" AND "Id" = NEW."FiscalYearId"
            RETURNING "Year" INTO y;
          IF NOT FOUND OR y <> NEW."FiscalYear" THEN
            RAISE EXCEPTION 'Invalid journal year' USING ERRCODE = '23514';
          END IF;
          -- Coordinate with existing proposal save/lock operations on the same row.
          UPDATE "FiscalPeriods" SET "Revision" = "Revision"
            WHERE "OrganizationId" = NEW."OrganizationId" AND "FiscalYearId" = NEW."FiscalYearId"
              AND "Month" = NEW."Month" AND "Revision" = NEW."PeriodRevision" AND "LockedAt" IS NULL;
          IF NOT FOUND THEN
            RAISE EXCEPTION 'Journal period is stale or locked' USING ERRCODE = '23514';
          END IF;
          SELECT * INTO p FROM "PostingProposals" WHERE "OrganizationId" = NEW."OrganizationId"
            AND "Id" = NEW."PostingId" FOR UPDATE;
          IF NOT FOUND OR p."CancelledAt" IS NOT NULL OR
            ROW(p."EventId",p."FiscalYearId",p."Month",p."PeriodRevision",p."AccountingDate",
                p."RuleVersion",p."ConfirmedBy",p."ConfirmedAt") IS DISTINCT FROM
            ROW(NEW."EventId",NEW."FiscalYearId",NEW."Month",NEW."PeriodRevision",NEW."AccountingDate",
                NEW."RuleVersion",NEW."ConfirmedBy",NEW."ConfirmedAt") THEN
            RAISE EXCEPTION 'Journal does not match confirmed proposal' USING ERRCODE = '23514';
          END IF;
          SELECT * INTO e FROM "AccountingEvents" WHERE "OrganizationId" = NEW."OrganizationId"
            AND "Id" = NEW."EventId";
          IF NOT FOUND OR
            ROW(e."DocumentId",e."DocumentRevision",e."PaymentId",e."PaymentEvidenceId",e."AllocationId",
                e."OccurredOn",e."Amount") IS DISTINCT FROM
            ROW(NEW."DocumentId",NEW."DocumentRevision",NEW."PaymentId",NEW."PaymentEvidenceId",NEW."AllocationId",
                NEW."EconomicDate",NEW."TotalDebit") THEN
            RAISE EXCEPTION 'Journal does not match accounting event' USING ERRCODE = '23514';
          END IF;
          IF NOT EXISTS (SELECT 1 FROM "OrganizationMembers" m WHERE m."OrganizationId" = NEW."OrganizationId"
              AND m."UserId" = NEW."RegisteredBy" AND m."Role" = 'owner') THEN
            RAISE EXCEPTION 'Journal registration requires owner scope' USING ERRCODE = '23514';
          END IF;
          IF NOT EXISTS (SELECT 1 FROM "PaymentAllocations" a WHERE a."OrganizationId" = NEW."OrganizationId"
              AND a."Id" = NEW."AllocationId" AND a."ReleasedAt" IS NULL) THEN
            RAISE EXCEPTION 'Journal allocation is not active' USING ERRCODE = '23514';
          END IF;
          NEW."RegistrationNumber" := taxora_allocate_journal_number(
            NEW."OrganizationId", NEW."FiscalYearId", NEW."Id", 0);
          RETURN NEW;
        END $$;

        CREATE FUNCTION taxora_reversal_admit() RETURNS trigger LANGUAGE plpgsql AS $$
        DECLARE
          j "JournalEntries"%ROWTYPE;
          y integer;
        BEGIN
          IF NEW."RegistrationNumber" <> 0 THEN
            RAISE EXCEPTION 'Registration number is assigned by the database' USING ERRCODE = '23514';
          END IF;
          UPDATE "FiscalYears" SET "Year" = "Year"
            WHERE "OrganizationId" = NEW."OrganizationId" AND "Id" = NEW."FiscalYearId"
            RETURNING "Year" INTO y;
          IF NOT FOUND OR y <> NEW."FiscalYear" THEN
            RAISE EXCEPTION 'Invalid reversal year' USING ERRCODE = '23514';
          END IF;
          UPDATE "FiscalPeriods" SET "Revision" = "Revision"
            WHERE "OrganizationId" = NEW."OrganizationId" AND "FiscalYearId" = NEW."FiscalYearId"
              AND "Month" = NEW."Month" AND "Revision" = NEW."PeriodRevision" AND "LockedAt" IS NULL;
          IF NOT FOUND THEN
            RAISE EXCEPTION 'Reversal period is stale or locked' USING ERRCODE = '23514';
          END IF;
          SELECT * INTO j FROM "JournalEntries" WHERE "OrganizationId" = NEW."OrganizationId"
            AND "Id" = NEW."OriginalEntryId";
          IF NOT FOUND OR j."FiscalYearId" <> NEW."FiscalYearId" OR
            j."FiscalYearId" <> NEW."OriginalFiscalYearId" OR
            j."RegistrationNumber" <> NEW."OriginalRegistrationNumber" OR
            NEW."AccountingDate" < j."AccountingDate" OR NEW."RegisteredAt" < j."RegisteredAt" OR
            NEW."TotalDebit" <> j."TotalCredit" OR NEW."TotalCredit" <> j."TotalDebit" THEN
            RAISE EXCEPTION 'Reversal does not match original journal entry' USING ERRCODE = '23514';
          END IF;
          IF NOT EXISTS (SELECT 1 FROM "OrganizationMembers" m WHERE m."OrganizationId" = NEW."OrganizationId"
              AND m."UserId" = NEW."RegisteredBy" AND m."Role" = 'owner') THEN
            RAISE EXCEPTION 'Reversal registration requires owner scope' USING ERRCODE = '23514';
          END IF;
          NEW."RegistrationNumber" := taxora_allocate_journal_number(
            NEW."OrganizationId", NEW."FiscalYearId", NEW."Id", 1);
          RETURN NEW;
        END $$;
        CREATE TRIGGER "TR_JournalReversals_Admit" BEFORE INSERT ON "JournalReversals"
          FOR EACH ROW EXECUTE FUNCTION taxora_reversal_admit();

        CREATE FUNCTION taxora_reversal_line_source() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          IF NOT EXISTS (
            SELECT 1 FROM "JournalReversals" r JOIN "JournalEntryLines" l
              ON l."OrganizationId" = r."OrganizationId" AND l."JournalEntryId" = r."OriginalEntryId"
            WHERE r."OrganizationId" = NEW."OrganizationId" AND r."Id" = NEW."JournalReversalId"
              AND l."LineNumber" = NEW."LineNumber" AND l."Account" = NEW."Account"
              AND l."Side" = 1 - NEW."Side" AND l."Amount" = NEW."Amount"
          ) THEN
            RAISE EXCEPTION 'Reversal line must exactly mirror original' USING ERRCODE = '23514';
          END IF;
          RETURN NEW;
        END $$;
        CREATE TRIGGER "TR_JournalReversalLines_Source" BEFORE INSERT ON "JournalReversalLines"
          FOR EACH ROW EXECUTE FUNCTION taxora_reversal_line_source();

        CREATE FUNCTION taxora_reversal_validate() RETURNS trigger LANGUAGE plpgsql AS $$
        DECLARE
          r "JournalReversals"%ROWTYPE;
          org uuid;
          entry_id uuid;
          n bigint;
          source_count bigint;
          last_line integer;
          debit numeric;
          credit numeric;
        BEGIN
          org := NEW."OrganizationId";
          IF TG_TABLE_NAME = 'JournalReversals' THEN
            entry_id := NEW."Id";
          ELSE
            entry_id := NEW."JournalReversalId";
          END IF;
          SELECT * INTO STRICT r FROM "JournalReversals" WHERE "OrganizationId" = org AND "Id" = entry_id;
          SELECT count(*), max("LineNumber"), COALESCE(sum("Amount") FILTER (WHERE "Side" = 0), 0),
            COALESCE(sum("Amount") FILTER (WHERE "Side" = 1), 0)
          INTO n,last_line,debit,credit FROM "JournalReversalLines"
            WHERE "OrganizationId" = org AND "JournalReversalId" = entry_id;
          SELECT count(*) INTO source_count FROM "JournalEntryLines"
            WHERE "OrganizationId" = org AND "JournalEntryId" = r."OriginalEntryId";
          IF n < 2 OR n <> source_count OR n <> last_line OR debit <> r."TotalDebit" OR credit <> r."TotalCredit" THEN
            RAISE EXCEPTION 'Reversal lines must be complete and balanced' USING ERRCODE = '23514';
          END IF;
          RETURN NULL;
        END $$;
        CREATE CONSTRAINT TRIGGER "TR_JournalReversals_Complete" AFTER INSERT ON "JournalReversals"
          DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION taxora_reversal_validate();
        CREATE CONSTRAINT TRIGGER "TR_JournalReversalLines_Complete" AFTER INSERT ON "JournalReversalLines"
          DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION taxora_reversal_validate();
        CREATE TRIGGER "TR_JournalReversals_Immutable" BEFORE UPDATE OR DELETE ON "JournalReversals"
          FOR EACH ROW EXECUTE FUNCTION taxora_journal_immutable();
        CREATE TRIGGER "TR_JournalReversals_NoTruncate" BEFORE TRUNCATE ON "JournalReversals"
          FOR EACH STATEMENT EXECUTE FUNCTION taxora_journal_immutable();
        CREATE TRIGGER "TR_JournalReversalLines_Immutable" BEFORE UPDATE OR DELETE ON "JournalReversalLines"
          FOR EACH ROW EXECUTE FUNCTION taxora_journal_immutable();
        CREATE TRIGGER "TR_JournalReversalLines_NoTruncate" BEFORE TRUNCATE ON "JournalReversalLines"
          FOR EACH STATEMENT EXECUTE FUNCTION taxora_journal_immutable();
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.NotSupportedException("Preserve registered journal and correction history.");
}
