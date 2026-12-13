using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

// Full audited withdrawal of an erroneous registration. Does not represent
// a refund, release bank evidence or authorize a replacement.
[DbContext(typeof(TaxoraDb))]
[Migration("20261213210000_TaxiJournalReversal")]
public sealed class TaxiJournalReversal : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE "TaxiJournalReversals" (
          "ReservationId" uuid PRIMARY KEY REFERENCES "TaxiJournalSettlements" ("ReservationId") ON DELETE RESTRICT,
          "OrganizationId" uuid NOT NULL,
          "FiscalYearId" uuid NOT NULL,
          "FiscalYear" integer NOT NULL,
          "Month" integer NOT NULL,
          "PeriodRevision" uuid NOT NULL,
          "CollectionReversalId" uuid NOT NULL UNIQUE,
          "FeeReversalId" uuid UNIQUE,
          "PayoutReversalId" uuid NOT NULL UNIQUE,
          "CollectionNumber" bigint NOT NULL DEFAULT 0,
          "FeeNumber" bigint,
          "PayoutNumber" bigint NOT NULL DEFAULT 0,
          "AccountingDate" date NOT NULL,
          "Reason" varchar(500) NOT NULL,
          "RegisteredBy" uuid NOT NULL REFERENCES "Users" ("Id") ON DELETE RESTRICT,
          "RegisteredAt" timestamptz NOT NULL,
          FOREIGN KEY ("OrganizationId","FiscalYearId","Month","PeriodRevision")
            REFERENCES "FiscalPeriods" ("OrganizationId","FiscalYearId","Month","OpenRevision") ON DELETE RESTRICT,
          CHECK ("CollectionReversalId"<>'00000000-0000-0000-0000-000000000000'
            AND "PayoutReversalId"<>'00000000-0000-0000-0000-000000000000'
            AND "CollectionReversalId"<>"PayoutReversalId"
            AND ("FeeReversalId" IS NULL OR ("FeeReversalId"<>'00000000-0000-0000-0000-000000000000'
              AND "FeeReversalId" NOT IN ("CollectionReversalId","PayoutReversalId")))),
          CHECK ("CollectionNumber">0 AND "PayoutNumber"=COALESCE("FeeNumber","CollectionNumber")+1
            AND (("FeeReversalId" IS NULL AND "FeeNumber" IS NULL) OR
                 ("FeeReversalId" IS NOT NULL AND "FeeNumber" IS NOT NULL AND "FeeNumber"="CollectionNumber"+1))),
          CHECK (EXTRACT(YEAR FROM "AccountingDate")="FiscalYear" AND EXTRACT(MONTH FROM "AccountingDate")="Month"),
          CHECK (length(btrim("Reason"))>0 AND "Reason"=btrim("Reason") AND "Reason" !~ '[[:cntrl:]]')
        );
        CREATE INDEX "IX_TaxiJournalReversals_Period" ON "TaxiJournalReversals" ("OrganizationId","FiscalYearId","Month");

        CREATE VIEW "TaxiJournalReversalEntries" AS
          SELECT r."OrganizationId",r."FiscalYearId",r."FiscalYear",r."Month",r."AccountingDate",
            r."RegisteredBy",r."RegisteredAt",r."Reason",s."ReportId" AS "DocumentId",
            s."SourceRevision" AS "DocumentRevision",v."Id",v."RegistrationNumber",v."OriginalEntryId",
            v."OriginalRegistrationNumber",v."EconomicDate",v."Total"
          FROM "TaxiJournalReversals" r JOIN "TaxiJournalSettlements" s ON s."ReservationId"=r."ReservationId"
          CROSS JOIN LATERAL (VALUES
            (r."CollectionReversalId",r."CollectionNumber",s."CollectionId",s."CollectionNumber",s."CollectionDate",s."Gross"),
            (r."FeeReversalId",r."FeeNumber",s."FeeId",s."FeeNumber",s."FeeDate",s."Fee"),
            (r."PayoutReversalId",r."PayoutNumber",s."PayoutId",s."PayoutNumber",s."PayoutDate",s."NetPayout")
          ) v("Id","RegistrationNumber","OriginalEntryId","OriginalRegistrationNumber","EconomicDate","Total")
          WHERE v."Id" IS NOT NULL;
        CREATE VIEW "TaxiJournalReversalLines" AS
          SELECT r."OrganizationId",r."Id" AS "EntryId",l."LineNumber",l."Account",
            1-l."Side" AS "Side",l."Amount"
          FROM "TaxiJournalReversalEntries" r JOIN "TaxiJournalEntryLines" l
            ON l."OrganizationId"=r."OrganizationId" AND l."EntryId"=r."OriginalEntryId";

        ALTER TABLE "JournalRegistrationNumbers" DROP CONSTRAINT "CK_JournalRegistrationNumbers_Kind";
        ALTER TABLE "JournalRegistrationNumbers" ADD CONSTRAINT "CK_JournalRegistrationNumbers_Kind" CHECK ("Kind" IN (0,1,2,3,4));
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
                  AND t."RegistrationNumber" = NEW."RegistrationNumber" AND t."Id" = NEW."EntryId")) THEN
            RAISE EXCEPTION 'Journal number must reference a registered entry' USING ERRCODE = '23514';
          END IF;
          RETURN NULL;
        END $$;

        CREATE FUNCTION taxora_taxi_reversal_admit() RETURNS trigger LANGUAGE plpgsql AS $$
        DECLARE original "TaxiJournalSettlements"%ROWTYPE; y integer;
        BEGIN
          IF current_setting('transaction_isolation')<>'serializable' OR NEW."CollectionNumber"<>0
            OR NEW."FeeNumber" IS NOT NULL OR NEW."PayoutNumber"<>0 THEN
            RAISE EXCEPTION 'Taxi reversal requires serializable database admission' USING ERRCODE='23514';
          END IF;
          IF NOT EXISTS (SELECT 1 FROM "OrganizationMembers" WHERE "OrganizationId"=NEW."OrganizationId"
            AND "UserId"=NEW."RegisteredBy" AND "Role"='owner') THEN
            RAISE EXCEPTION 'Taxi reversal requires owner' USING ERRCODE='23514';
          END IF;
          UPDATE "FiscalYears" SET "Year"="Year" WHERE "OrganizationId"=NEW."OrganizationId" AND "Id"=NEW."FiscalYearId"
            RETURNING "Year" INTO y;
          IF NOT FOUND OR y<>NEW."FiscalYear" THEN RAISE EXCEPTION 'Invalid reversal year' USING ERRCODE='23514'; END IF;
          SELECT * INTO original FROM "TaxiJournalSettlements" WHERE "ReservationId"=NEW."ReservationId"
            AND "OrganizationId"=NEW."OrganizationId" AND "FiscalYearId"=NEW."FiscalYearId"
            AND "FiscalYear"=NEW."FiscalYear" AND "Month"=NEW."Month";
          IF NOT FOUND OR (original."FeeId" IS NULL)<>(NEW."FeeReversalId" IS NULL)
            OR NEW."AccountingDate"<original."PayoutDate" OR NEW."RegisteredAt"<original."RegisteredAt"
            OR NEW."AccountingDate">(NEW."RegisteredAt" AT TIME ZONE 'Europe/Stockholm')::date THEN
            RAISE EXCEPTION 'Taxi reversal must cover entire original in same month' USING ERRCODE='23514';
          END IF;
          UPDATE "FiscalPeriods" SET "Revision"="Revision" WHERE "OrganizationId"=NEW."OrganizationId"
            AND "FiscalYearId"=NEW."FiscalYearId" AND "Month"=NEW."Month" AND "Revision"=NEW."PeriodRevision"
            AND "OpenRevision"=NEW."PeriodRevision" AND "LockedAt" IS NULL;
          IF NOT FOUND THEN RAISE EXCEPTION 'Taxi reversal period stale or locked' USING ERRCODE='23514'; END IF;
          NEW."CollectionNumber":=taxora_allocate_journal_number(NEW."OrganizationId",NEW."FiscalYearId",NEW."CollectionReversalId",4);
          IF NEW."FeeReversalId" IS NOT NULL THEN
            NEW."FeeNumber":=taxora_allocate_journal_number(NEW."OrganizationId",NEW."FiscalYearId",NEW."FeeReversalId",4);
          END IF;
          NEW."PayoutNumber":=taxora_allocate_journal_number(NEW."OrganizationId",NEW."FiscalYearId",NEW."PayoutReversalId",4);
          RETURN NEW;
        END $$;
        CREATE TRIGGER "TR_TaxiJournalReversals_Admit" BEFORE INSERT ON "TaxiJournalReversals"
          FOR EACH ROW EXECUTE FUNCTION taxora_taxi_reversal_admit();
        CREATE TRIGGER "TR_TaxiJournalReversals_Immutable" BEFORE UPDATE OR DELETE ON "TaxiJournalReversals"
          FOR EACH ROW EXECUTE FUNCTION taxora_journal_immutable();
        CREATE TRIGGER "TR_TaxiJournalReversals_NoTruncate" BEFORE TRUNCATE ON "TaxiJournalReversals"
          FOR EACH STATEMENT EXECUTE FUNCTION taxora_journal_immutable();

        -- A reversal is an unresolved reconciliation exception until a future
        -- audited replacement/reassignment exists. Do not silently close it.
        CREATE FUNCTION taxora_taxi_unresolved_period_guard() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          IF OLD."LockedAt" IS NULL AND NEW."LockedAt" IS NOT NULL
            AND EXISTS (SELECT 1 FROM "TaxiJournalReversals" r WHERE r."OrganizationId"=OLD."OrganizationId"
              AND r."FiscalYearId"=OLD."FiscalYearId" AND r."Month"=OLD."Month") THEN
            RAISE EXCEPTION 'Unresolved taxi reversal prevents period lock' USING ERRCODE='23514',CONSTRAINT='CK_TaxiReversal_UnresolvedPeriod';
          END IF;
          RETURN NEW;
        END $$;
        CREATE TRIGGER "TR_TaxiJournalReversals_PeriodGuard" BEFORE UPDATE OF "LockedAt" ON "FiscalPeriods"
          FOR EACH ROW EXECUTE FUNCTION taxora_taxi_unresolved_period_guard();
        """);
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.NotSupportedException("Preserve taxi correction history.");
}
