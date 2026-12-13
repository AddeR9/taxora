using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261212235000_JournalPersistenceFoundation")]
public sealed class JournalPersistenceFoundation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE "JournalEntries" (
          "Id" uuid NOT NULL,
          "OrganizationId" uuid NOT NULL,
          "FiscalYearId" uuid NOT NULL,
          "FiscalYear" integer NOT NULL,
          "Month" integer NOT NULL,
          "PeriodRevision" uuid NOT NULL,
          "RegistrationNumber" bigint NOT NULL DEFAULT 0,
          "PostingId" uuid NOT NULL,
          "EventId" uuid NOT NULL,
          "DocumentId" uuid NOT NULL,
          "DocumentRevision" uuid NOT NULL,
          "PaymentId" uuid NOT NULL,
          "PaymentEvidenceId" uuid NOT NULL,
          "AllocationId" uuid NOT NULL,
          "AccountingDate" date NOT NULL,
          "EconomicDate" date NOT NULL,
          "Description" character varying(500) NOT NULL,
          "RuleVersion" character varying(100) NOT NULL,
          "ConfirmedBy" uuid NOT NULL,
          "ConfirmedAt" timestamp with time zone NOT NULL,
          "RegisteredBy" uuid NOT NULL,
          "RegisteredAt" timestamp with time zone NOT NULL,
          "TotalDebit" numeric NOT NULL,
          "TotalCredit" numeric NOT NULL,
          CONSTRAINT "PK_JournalEntries" PRIMARY KEY ("Id"),
          CONSTRAINT "AK_JournalEntries_TenantId" UNIQUE ("OrganizationId", "Id"),
          CONSTRAINT "CK_JournalEntries_Identity" CHECK ("Id" <> '00000000-0000-0000-0000-000000000000'),
          CONSTRAINT "CK_JournalEntries_RegistrationNumber" CHECK ("RegistrationNumber" > 0),
          CONSTRAINT "CK_JournalEntries_Period" CHECK ("FiscalYear" BETWEEN 1 AND 9999 AND "Month" BETWEEN 1 AND 12 AND EXTRACT(YEAR FROM "AccountingDate") = "FiscalYear" AND EXTRACT(MONTH FROM "AccountingDate") = "Month"),
          CONSTRAINT "CK_JournalEntries_Dates" CHECK ("AccountingDate" > DATE '0001-01-01' AND "EconomicDate" > DATE '0001-01-01' AND "RegisteredAt" >= "ConfirmedAt"),
          CONSTRAINT "CK_JournalEntries_Description" CHECK (length(btrim("Description")) > 0 AND "Description" = btrim("Description")),
          CONSTRAINT "CK_JournalEntries_RuleVersion" CHECK (length(btrim("RuleVersion")) > 0 AND "RuleVersion" = btrim("RuleVersion")),
          CONSTRAINT "CK_JournalEntries_Totals" CHECK ("TotalDebit" > 0 AND "TotalDebit" <= 9999999999999999.99 AND "TotalDebit" = trunc("TotalDebit", 2) AND "TotalDebit" = "TotalCredit"),
          CONSTRAINT "FK_JournalEntries_Postings" FOREIGN KEY ("OrganizationId", "PostingId") REFERENCES "PostingProposals" ("OrganizationId", "Id") ON DELETE RESTRICT,
          CONSTRAINT "FK_JournalEntries_Events" FOREIGN KEY ("OrganizationId", "EventId") REFERENCES "AccountingEvents" ("OrganizationId", "Id") ON DELETE RESTRICT,
          CONSTRAINT "FK_JournalEntries_Periods" FOREIGN KEY ("OrganizationId", "FiscalYearId", "Month", "PeriodRevision") REFERENCES "FiscalPeriods" ("OrganizationId", "FiscalYearId", "Month", "OpenRevision") ON DELETE RESTRICT,
          CONSTRAINT "FK_JournalEntries_ConfirmedBy" FOREIGN KEY ("ConfirmedBy") REFERENCES "Users" ("Id") ON DELETE RESTRICT,
          CONSTRAINT "FK_JournalEntries_RegisteredBy" FOREIGN KEY ("RegisteredBy") REFERENCES "Users" ("Id") ON DELETE RESTRICT
        );
        CREATE UNIQUE INDEX "IX_JournalEntries_Registration" ON "JournalEntries" ("OrganizationId", "FiscalYearId", "RegistrationNumber");
        CREATE UNIQUE INDEX "IX_JournalEntries_OrganizationId_PostingId" ON "JournalEntries" ("OrganizationId", "PostingId");
        CREATE UNIQUE INDEX "IX_JournalEntries_OrganizationId_EventId" ON "JournalEntries" ("OrganizationId", "EventId");
        CREATE INDEX "IX_JournalEntries_Period" ON "JournalEntries" ("OrganizationId", "FiscalYearId", "Month", "PeriodRevision");
        CREATE INDEX "IX_JournalEntries_ConfirmedBy" ON "JournalEntries" ("ConfirmedBy");
        CREATE INDEX "IX_JournalEntries_RegisteredBy" ON "JournalEntries" ("RegisteredBy");
        CREATE TABLE "JournalEntryLines" (
          "OrganizationId" uuid NOT NULL,
          "JournalEntryId" uuid NOT NULL,
          "LineNumber" integer NOT NULL,
          "Account" character varying(4) NOT NULL,
          "Side" integer NOT NULL,
          "Amount" numeric NOT NULL,
          CONSTRAINT "PK_JournalEntryLines" PRIMARY KEY ("OrganizationId", "JournalEntryId", "LineNumber"),
          CONSTRAINT "CK_JournalEntryLines_Amount" CHECK ("Amount" > 0 AND "Amount" <= 9999999999999999.99 AND "Amount" = trunc("Amount", 2)),
          CONSTRAINT "CK_JournalEntryLines_Side" CHECK ("Side" IN (0, 1)),
          CONSTRAINT "CK_JournalEntryLines_Account" CHECK ("Account" ~ '^[1-9][0-9]{3}$'),
          CONSTRAINT "CK_JournalEntryLines_Number" CHECK ("LineNumber" BETWEEN 1 AND 1000),
          CONSTRAINT "FK_JournalEntryLines_Entries" FOREIGN KEY ("OrganizationId", "JournalEntryId") REFERENCES "JournalEntries" ("OrganizationId", "Id") ON DELETE RESTRICT
        );

        -- Serialize registration for this organization/year using a transactional
        -- write lock on the fiscal-year row. Rollback never consumes a number.
        CREATE FUNCTION taxora_journal_admit() RETURNS trigger LANGUAGE plpgsql AS $$
        DECLARE
          p "PostingProposals"%ROWTYPE;
          e "AccountingEvents"%ROWTYPE;
          y integer;
          last_number bigint;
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
          SELECT COALESCE(MAX("RegistrationNumber"), 0) INTO last_number FROM "JournalEntries"
            WHERE "OrganizationId" = NEW."OrganizationId" AND "FiscalYearId" = NEW."FiscalYearId";
          NEW."RegistrationNumber" := last_number + 1;
          RETURN NEW;
        END $$;
        CREATE TRIGGER "TR_JournalEntries_Admit" BEFORE INSERT ON "JournalEntries"
          FOR EACH ROW EXECUTE FUNCTION taxora_journal_admit();

        CREATE FUNCTION taxora_journal_immutable() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          RAISE EXCEPTION 'Journal history is append-only' USING ERRCODE = '23514';
        END $$;
        CREATE TRIGGER "TR_JournalEntries_Immutable" BEFORE UPDATE OR DELETE ON "JournalEntries"
          FOR EACH ROW EXECUTE FUNCTION taxora_journal_immutable();
        CREATE TRIGGER "TR_JournalEntryLines_Immutable" BEFORE UPDATE OR DELETE ON "JournalEntryLines"
          FOR EACH ROW EXECUTE FUNCTION taxora_journal_immutable();
        CREATE TRIGGER "TR_JournalEntries_NoTruncate" BEFORE TRUNCATE ON "JournalEntries"
          FOR EACH STATEMENT EXECUTE FUNCTION taxora_journal_immutable();
        CREATE TRIGGER "TR_JournalEntryLines_NoTruncate" BEFORE TRUNCATE ON "JournalEntryLines"
          FOR EACH STATEMENT EXECUTE FUNCTION taxora_journal_immutable();

        -- Every inserted line must be the exact source line. The deferred header
        -- check runs once per entry at commit after all its lines have been inserted.
        CREATE FUNCTION taxora_journal_line_source() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          IF NOT EXISTS (
            SELECT 1 FROM "JournalEntries" j JOIN "PostingProposalLines" p
              ON p."OrganizationId" = j."OrganizationId" AND p."PostingId" = j."PostingId"
            WHERE j."OrganizationId" = NEW."OrganizationId" AND j."Id" = NEW."JournalEntryId"
              AND p."LineNumber" = NEW."LineNumber" AND p."Account" = NEW."Account"
              AND p."Side" = NEW."Side" AND p."Amount" = NEW."Amount"
          ) THEN
            RAISE EXCEPTION 'Journal line does not match confirmed proposal' USING ERRCODE = '23514';
          END IF;
          RETURN NEW;
        END $$;
        CREATE TRIGGER "TR_JournalEntryLines_Source" BEFORE INSERT ON "JournalEntryLines"
          FOR EACH ROW EXECUTE FUNCTION taxora_journal_line_source();

        CREATE FUNCTION taxora_journal_validate() RETURNS trigger LANGUAGE plpgsql AS $$
        DECLARE
          j "JournalEntries"%ROWTYPE;
          org uuid;
          entry_id uuid;
          n bigint;
          source_count bigint;
          last_line integer;
          debit numeric;
          credit numeric;
        BEGIN
          org := NEW."OrganizationId";
          IF TG_TABLE_NAME = 'JournalEntries' THEN
            entry_id := NEW."Id";
          ELSE
            entry_id := NEW."JournalEntryId";
          END IF;
          SELECT * INTO STRICT j FROM "JournalEntries" WHERE "OrganizationId" = org AND "Id" = entry_id;
          SELECT count(*), max("LineNumber"), COALESCE(sum("Amount") FILTER (WHERE "Side" = 0), 0),
            COALESCE(sum("Amount") FILTER (WHERE "Side" = 1), 0)
          INTO n,last_line,debit,credit FROM "JournalEntryLines" WHERE "OrganizationId" = org AND "JournalEntryId" = entry_id;
          SELECT count(*) INTO source_count FROM "PostingProposalLines"
            WHERE "OrganizationId" = org AND "PostingId" = j."PostingId";
          IF n < 2 OR n <> source_count OR n <> last_line OR debit <> j."TotalDebit" OR credit <> j."TotalCredit" THEN
            RAISE EXCEPTION 'Journal lines must be complete and balanced' USING ERRCODE = '23514';
          END IF;
          RETURN NULL;
        END $$;
        CREATE CONSTRAINT TRIGGER "TR_JournalEntries_Complete" AFTER INSERT ON "JournalEntries"
          DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION taxora_journal_validate();
        CREATE CONSTRAINT TRIGGER "TR_JournalEntryLines_Complete" AFTER INSERT ON "JournalEntryLines"
          DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION taxora_journal_validate();
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.NotSupportedException("Preserve registered journal history.");
}
