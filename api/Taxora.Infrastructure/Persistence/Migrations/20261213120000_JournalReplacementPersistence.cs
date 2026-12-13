using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261213120000_JournalReplacementPersistence")]
public sealed class JournalReplacementPersistence : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE "JournalReversals" ADD COLUMN "ReplacementRequired" boolean NOT NULL DEFAULT false;
        ALTER TABLE "JournalRegistrationNumbers" DROP CONSTRAINT "JournalRegistrationNumbers_Kind_check";
        ALTER TABLE "JournalRegistrationNumbers" ADD CONSTRAINT "CK_JournalRegistrationNumbers_Kind" CHECK ("Kind" IN (0,1,2));

        CREATE TABLE "JournalReplacements" (
          "Id" uuid NOT NULL,
          "OrganizationId" uuid NOT NULL,
          "FiscalYearId" uuid NOT NULL,
          "ReversalId" uuid NOT NULL,
          "RegistrationNumber" bigint NOT NULL DEFAULT 0,
          "ExpenseAccount" character varying(4) NOT NULL,
          CONSTRAINT "PK_JournalReplacements" PRIMARY KEY ("Id"),
          CONSTRAINT "CK_JournalReplacements_Identity" CHECK ("Id" <> '00000000-0000-0000-0000-000000000000' AND "Id" <> "ReversalId"),
          CONSTRAINT "CK_JournalReplacements_Number" CHECK ("RegistrationNumber" > 0),
          CONSTRAINT "CK_JournalReplacements_Account" CHECK ("ExpenseAccount" IN ('5611','5612','5613','5615','5616','5619','6212','6530')),
          CONSTRAINT "FK_JournalReplacements_Reversal" FOREIGN KEY ("OrganizationId","ReversalId")
            REFERENCES "JournalReversals" ("OrganizationId","Id") ON DELETE RESTRICT
        );
        CREATE UNIQUE INDEX "IX_JournalReplacements_OrganizationId_ReversalId" ON "JournalReplacements" ("OrganizationId","ReversalId");
        CREATE UNIQUE INDEX "IX_JournalReplacements_Registration" ON "JournalReplacements" ("OrganizationId","FiscalYearId","RegistrationNumber");
        CREATE TRIGGER "TR_JournalReplacements_Immutable" BEFORE UPDATE OR DELETE ON "JournalReplacements"
          FOR EACH ROW EXECUTE FUNCTION taxora_journal_immutable();
        CREATE TRIGGER "TR_JournalReplacements_NoTruncate" BEFORE TRUNCATE ON "JournalReplacements"
          FOR EACH STATEMENT EXECUTE FUNCTION taxora_journal_immutable();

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
                  AND p."RegistrationNumber" = NEW."RegistrationNumber" AND p."Id" = NEW."EntryId")) THEN
            RAISE EXCEPTION 'Journal number must reference a registered entry' USING ERRCODE = '23514';
          END IF;
          RETURN NULL;
        END $$;

        CREATE FUNCTION taxora_replacement_admit() RETURNS trigger LANGUAGE plpgsql AS $$
        DECLARE
          r "JournalReversals"%ROWTYPE;
          j "JournalEntries"%ROWTYPE;
          n bigint;
          first_account text;
        BEGIN
          SELECT * INTO r FROM "JournalReversals" WHERE "OrganizationId" = NEW."OrganizationId" AND "Id" = NEW."ReversalId";
          IF NOT FOUND OR NOT r."ReplacementRequired" OR NEW."RegistrationNumber" <> 0 OR
              r."FiscalYearId" <> NEW."FiscalYearId" THEN
            RAISE EXCEPTION 'Replacement requires paired reversal' USING ERRCODE = '23514';
          END IF;
          UPDATE "FiscalYears" SET "Year" = "Year" WHERE "OrganizationId" = NEW."OrganizationId" AND "Id" = NEW."FiscalYearId";
          UPDATE "FiscalPeriods" SET "Revision" = "Revision" WHERE "OrganizationId" = r."OrganizationId"
            AND "FiscalYearId" = r."FiscalYearId" AND "Month" = r."Month" AND "Revision" = r."PeriodRevision" AND "LockedAt" IS NULL;
          IF NOT FOUND THEN RAISE EXCEPTION 'Replacement period unavailable' USING ERRCODE = '23514'; END IF;
          SELECT * INTO STRICT j FROM "JournalEntries" WHERE "OrganizationId" = r."OrganizationId" AND "Id" = r."OriginalEntryId";
          IF j."RuleVersion" <> 'cash-ordinary-expense-v1' OR j."Month" <> r."Month" THEN
            RAISE EXCEPTION 'Only same-month ordinary cash reclassification supported' USING ERRCODE = '23514';
          END IF;
          SELECT count(*) INTO n FROM "JournalEntryLines" WHERE "OrganizationId" = j."OrganizationId" AND "JournalEntryId" = j."Id";
          SELECT "Account" INTO first_account FROM "JournalEntryLines" WHERE "OrganizationId" = j."OrganizationId"
            AND "JournalEntryId" = j."Id" AND "LineNumber" = 1 AND "Side" = 0;
          IF n NOT IN (2,3) OR first_account IS NULL OR first_account = NEW."ExpenseAccount" OR
             first_account NOT IN ('5611','5612','5613','5615','5616','5619','6212','6530') OR
             NOT EXISTS (SELECT 1 FROM "JournalEntryLines" WHERE "OrganizationId" = j."OrganizationId"
               AND "JournalEntryId" = j."Id" AND "LineNumber" = n AND "Side" = 1
               AND "Account" IN ('1930','1910','2018') AND "Amount" = j."TotalCredit") OR
             (n = 3 AND NOT EXISTS (SELECT 1 FROM "JournalEntryLines" WHERE "OrganizationId" = j."OrganizationId"
               AND "JournalEntryId" = j."Id" AND "LineNumber" = 2 AND "Side" = 0 AND "Account" = '2641')) THEN
            RAISE EXCEPTION 'Unsupported original expense lines' USING ERRCODE = '23514';
          END IF;
          NEW."RegistrationNumber" := taxora_allocate_journal_number(NEW."OrganizationId",NEW."FiscalYearId",NEW."Id",2);
          IF NEW."RegistrationNumber" <> r."RegistrationNumber" + 1 THEN
            RAISE EXCEPTION 'Replacement must immediately follow reversal' USING ERRCODE = '23514';
          END IF;
          RETURN NEW;
        END $$;
        CREATE TRIGGER "TR_JournalReplacements_Admit" BEFORE INSERT ON "JournalReplacements"
          FOR EACH ROW EXECUTE FUNCTION taxora_replacement_admit();

        CREATE FUNCTION taxora_reversal_require_replacement() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          IF NEW."ReplacementRequired" AND NOT EXISTS (SELECT 1 FROM "JournalReplacements" p
            WHERE p."OrganizationId" = NEW."OrganizationId" AND p."ReversalId" = NEW."Id") THEN
            RAISE EXCEPTION 'Paired replacement missing' USING ERRCODE = '23514';
          END IF;
          RETURN NULL;
        END $$;
        CREATE CONSTRAINT TRIGGER "TR_JournalReversals_ReplacementRequired" AFTER INSERT ON "JournalReversals"
          DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION taxora_reversal_require_replacement();

        -- Deterministic lines from immutable original amounts; no independent
        -- mutable or duplicated payment facts. Read-only join projection.
        CREATE VIEW "JournalReplacementLines" AS
          SELECT p."OrganizationId", p."Id" AS "JournalReplacementId", l."LineNumber",
            CASE WHEN l."LineNumber" = 1 THEN p."ExpenseAccount" ELSE l."Account" END AS "Account",
            l."Side", l."Amount"
          FROM "JournalReplacements" p JOIN "JournalReversals" r
            ON r."OrganizationId" = p."OrganizationId" AND r."Id" = p."ReversalId"
          JOIN "JournalEntryLines" l ON l."OrganizationId" = r."OrganizationId" AND l."JournalEntryId" = r."OriginalEntryId";
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.NotSupportedException("Preserve correction and replacement history.");
}
