using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

// Narrow account-only correction. Original economic facts and consumed bank
// evidence are unchanged; neither a refund nor a second bank payment is created.
[DbContext(typeof(TaxoraDb))]
[Migration("20261213220000_TaxiJournalReplacement")]
public sealed class TaxiJournalReplacement : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE "TaxiJournalReplacements" (
          "ReservationId" uuid PRIMARY KEY REFERENCES "TaxiJournalReversals" ("ReservationId") ON DELETE RESTRICT,
          "OrganizationId" uuid NOT NULL,
          "FiscalYearId" uuid NOT NULL,
          "FiscalYear" integer NOT NULL,
          "Month" integer NOT NULL,
          "PeriodRevision" uuid NOT NULL,
          "CollectionReplacementId" uuid NOT NULL UNIQUE,
          "FeeReplacementId" uuid UNIQUE,
          "PayoutReplacementId" uuid NOT NULL UNIQUE,
          "CollectionNumber" bigint NOT NULL DEFAULT 0,
          "FeeNumber" bigint,
          "PayoutNumber" bigint NOT NULL DEFAULT 0,
          "SalesAccount" varchar(4) NOT NULL,
          "FeeAccount" varchar(4),
          "AccountingDate" date NOT NULL,
          "RegisteredBy" uuid NOT NULL REFERENCES "Users" ("Id") ON DELETE RESTRICT,
          "RegisteredAt" timestamptz NOT NULL,
          FOREIGN KEY ("OrganizationId","FiscalYearId","Month","PeriodRevision")
            REFERENCES "FiscalPeriods" ("OrganizationId","FiscalYearId","Month","OpenRevision") ON DELETE RESTRICT,
          CHECK ("CollectionReplacementId"<>'00000000-0000-0000-0000-000000000000'
            AND "PayoutReplacementId"<>'00000000-0000-0000-0000-000000000000'
            AND "CollectionReplacementId"<>"PayoutReplacementId"
            AND ("FeeReplacementId" IS NULL OR ("FeeReplacementId"<>'00000000-0000-0000-0000-000000000000'
              AND "FeeReplacementId" NOT IN ("CollectionReplacementId","PayoutReplacementId")))),
          CHECK ("CollectionNumber">0 AND "PayoutNumber"=COALESCE("FeeNumber","CollectionNumber")+1
            AND (("FeeReplacementId" IS NULL AND "FeeNumber" IS NULL AND "FeeAccount" IS NULL) OR
                 ("FeeReplacementId" IS NOT NULL AND "FeeNumber" IS NOT NULL AND "FeeAccount" IS NOT NULL
                  AND "FeeNumber"="CollectionNumber"+1))),
          CHECK ("SalesAccount" ~ '^3[0-9]{3}$' AND ("FeeAccount" IS NULL OR "FeeAccount" ~ '^[4567][0-9]{3}$')),
          CHECK (EXTRACT(YEAR FROM "AccountingDate")="FiscalYear" AND EXTRACT(MONTH FROM "AccountingDate")="Month")
        );
        CREATE VIEW "TaxiJournalReplacementEntries" AS
          SELECT p."OrganizationId",p."FiscalYearId",p."FiscalYear",p."Month",p."AccountingDate",
            p."RegisteredBy",p."RegisteredAt",r."Reason",s."ReportId" AS "DocumentId",
            s."SourceRevision" AS "DocumentRevision",v."Id",v."RegistrationNumber",v."OriginalEntryId",
            v."OriginalRegistrationNumber",v."ReversalId",v."EconomicDate",v."Total"
          FROM "TaxiJournalReplacements" p
          JOIN "TaxiJournalReversals" r ON r."ReservationId"=p."ReservationId"
          JOIN "TaxiJournalSettlements" s ON s."ReservationId"=p."ReservationId"
          CROSS JOIN LATERAL (VALUES
            (p."CollectionReplacementId",p."CollectionNumber",s."CollectionId",s."CollectionNumber",r."CollectionReversalId",s."CollectionDate",s."Gross"),
            (p."FeeReplacementId",p."FeeNumber",s."FeeId",s."FeeNumber",r."FeeReversalId",s."FeeDate",s."Fee"),
            (p."PayoutReplacementId",p."PayoutNumber",s."PayoutId",s."PayoutNumber",r."PayoutReversalId",s."PayoutDate",s."NetPayout")
          ) v("Id","RegistrationNumber","OriginalEntryId","OriginalRegistrationNumber","ReversalId","EconomicDate","Total")
          WHERE v."Id" IS NOT NULL;
        CREATE VIEW "TaxiJournalReplacementLines" AS
          SELECT p."OrganizationId",v."EntryId",v."LineNumber",v."Account",v."Side",v."Amount"
          FROM "TaxiJournalReplacements" p JOIN "TaxiJournalSettlements" s ON s."ReservationId"=p."ReservationId"
          CROSS JOIN LATERAL (VALUES
            (p."CollectionReplacementId",1,s."ClearingAccount",0,s."Gross"),
            (p."CollectionReplacementId",2,p."SalesAccount",1,s."Gross"-s."OutputVat"),
            (p."CollectionReplacementId",3,'2631',1,s."OutputVat"),
            (p."FeeReplacementId",1,p."FeeAccount",0,s."Fee"-s."InputVat"),
            (p."FeeReplacementId",2,'2641',0,s."InputVat"),
            (p."FeeReplacementId",3,s."ClearingAccount",1,s."Fee"),
            (p."PayoutReplacementId",1,s."BankAccount",0,s."NetPayout"),
            (p."PayoutReplacementId",2,s."ClearingAccount",1,s."NetPayout")
          ) v("EntryId","LineNumber","Account","Side","Amount") WHERE v."EntryId" IS NOT NULL;

        ALTER TABLE "JournalRegistrationNumbers" DROP CONSTRAINT "CK_JournalRegistrationNumbers_Kind";
        ALTER TABLE "JournalRegistrationNumbers" ADD CONSTRAINT "CK_JournalRegistrationNumbers_Kind" CHECK ("Kind" IN (0,1,2,3,4,5));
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
                  AND t."RegistrationNumber" = NEW."RegistrationNumber" AND t."Id" = NEW."EntryId")) THEN
            RAISE EXCEPTION 'Journal number must reference a registered entry' USING ERRCODE = '23514';
          END IF;
          RETURN NULL;
        END $$;

        CREATE FUNCTION taxora_taxi_replacement_admit() RETURNS trigger LANGUAGE plpgsql AS $$
        DECLARE original "TaxiJournalSettlements"%ROWTYPE; correction "TaxiJournalReversals"%ROWTYPE;
          claim "TaxiPayoutReservations"%ROWTYPE; y integer;
        BEGIN
          IF current_setting('transaction_isolation')<>'serializable' OR NEW."CollectionNumber"<>0
            OR NEW."FeeNumber" IS NOT NULL OR NEW."PayoutNumber"<>0 THEN
            RAISE EXCEPTION 'Taxi replacement requires serializable database admission' USING ERRCODE='23514';
          END IF;
          IF NOT EXISTS (SELECT 1 FROM "OrganizationMembers" WHERE "OrganizationId"=NEW."OrganizationId"
            AND "UserId"=NEW."RegisteredBy" AND "Role"='owner') THEN
            RAISE EXCEPTION 'Taxi replacement requires owner' USING ERRCODE='23514';
          END IF;
          UPDATE "FiscalYears" SET "Year"="Year" WHERE "OrganizationId"=NEW."OrganizationId" AND "Id"=NEW."FiscalYearId"
            RETURNING "Year" INTO y;
          IF NOT FOUND OR y<>NEW."FiscalYear" THEN RAISE EXCEPTION 'Invalid replacement year' USING ERRCODE='23514'; END IF;
          SELECT * INTO original FROM "TaxiJournalSettlements" WHERE "ReservationId"=NEW."ReservationId"
            AND "OrganizationId"=NEW."OrganizationId" AND "FiscalYearId"=NEW."FiscalYearId"
            AND "FiscalYear"=NEW."FiscalYear" AND "Month"=NEW."Month";
          IF NOT FOUND OR (original."FeeId" IS NULL)<>(NEW."FeeReplacementId" IS NULL)
            OR (original."FeeId" IS NULL)<>(NEW."FeeAccount" IS NULL)
            OR ROW(original."SalesAccount",original."FeeAccount") IS NOT DISTINCT FROM ROW(NEW."SalesAccount",NEW."FeeAccount") THEN
            RAISE EXCEPTION 'Taxi replacement requires changed accounts only' USING ERRCODE='23514';
          END IF;
          SELECT * INTO correction FROM "TaxiJournalReversals" WHERE "ReservationId"=NEW."ReservationId"
            AND "OrganizationId"=NEW."OrganizationId" AND "FiscalYearId"=NEW."FiscalYearId"
            AND "FiscalYear"=NEW."FiscalYear" AND "Month"=NEW."Month";
          IF NOT FOUND OR NEW."AccountingDate"<correction."AccountingDate" OR NEW."RegisteredAt"<correction."RegisteredAt"
            OR NEW."AccountingDate">(NEW."RegisteredAt" AT TIME ZONE 'Europe/Stockholm')::date THEN
            RAISE EXCEPTION 'Replacement must follow original reversal in same month' USING ERRCODE='23514';
          END IF;
          UPDATE "FiscalPeriods" SET "Revision"="Revision" WHERE "OrganizationId"=NEW."OrganizationId"
            AND "FiscalYearId"=NEW."FiscalYearId" AND "Month"=NEW."Month" AND "Revision"=NEW."PeriodRevision"
            AND "OpenRevision"=NEW."PeriodRevision" AND "LockedAt" IS NULL;
          IF NOT FOUND THEN RAISE EXCEPTION 'Taxi replacement period stale or locked' USING ERRCODE='23514'; END IF;
          -- Do not resolve an exception if the original source or matching bank
          -- window has become ambiguous since registration.
          IF NOT EXISTS (SELECT 1 FROM "AccountingDocuments" d WHERE d."Id"=original."ReportId"
            AND d."OrganizationId"=NEW."OrganizationId" AND d."Revision"=original."SourceRevision"
            AND d."ExcludedAt" IS NULL AND d."Status"<>'excluded' AND d."AnalysisState"='income_review')
            OR EXISTS (SELECT 1 FROM "MonthlyReports" WHERE "OrganizationId"=NEW."OrganizationId"
              AND "Period"=make_date(y,NEW."Month",1))
            OR EXISTS (SELECT 1 FROM "AccountingDocuments" d WHERE d."OrganizationId"=NEW."OrganizationId"
              AND d."Period"=make_date(y,NEW."Month",1) AND d."Id"<>original."ReportId"
              AND (d."IncomeStatementJson" IS NOT NULL OR d."AnalysisState" IN ('income_review','manual_akarnet'))) THEN
            RAISE EXCEPTION 'Taxi replacement source conflict' USING ERRCODE='23514';
          END IF;
          SELECT * INTO claim FROM "TaxiPayoutReservations" WHERE "Id"=NEW."ReservationId"
            AND "OrganizationId"=NEW."OrganizationId" AND "ReleasedAt" IS NULL FOR UPDATE;
          IF NOT FOUND THEN RAISE EXCEPTION 'Missing consumed bank evidence' USING ERRCODE='23514'; END IF;
          UPDATE "BankImportTransactions" SET "RowNumber"="RowNumber" WHERE "Id"=claim."TransactionId";
          PERFORM 1 FROM "BankImportTransactions" t JOIN "BankImportBatches" b ON b."Id"=t."BatchId"
            JOIN "BankImportAccounts" a ON a."Id"=b."AccountId"
            JOIN "BankLedgerMappings" m ON m."BankAccountId"=a."Id" AND m."OrganizationId"=a."OrganizationId"
            WHERE t."Id"=claim."TransactionId" AND a."OrganizationId"=NEW."OrganizationId" AND a."Kind"='business'
            AND m."Id"=claim."MappingId" AND m."LedgerAccount"=original."BankAccount" AND t."Amount"=claim."Amount"
            AND t."BookingDate"=claim."BookingDate" AND t."Description" COLLATE "C"=claim."Reference";
          IF NOT FOUND OR EXISTS (SELECT 1 FROM "BankTransactionReviews" WHERE "TransactionId"=claim."TransactionId")
            OR EXISTS (SELECT 1 FROM "BankDocumentLinks" WHERE "TransactionId"=claim."TransactionId" AND "ReleasedAt" IS NULL)
            OR EXISTS (SELECT 1 FROM "BankSettlementSources" WHERE "TransactionId"=claim."TransactionId")
            OR (SELECT count(*) FROM "BankImportTransactions" t JOIN "BankImportBatches" b ON b."Id"=t."BatchId"
                JOIN "BankImportAccounts" a ON a."Id"=b."AccountId" WHERE a."OrganizationId"=NEW."OrganizationId"
                AND a."Kind"='business' AND t."Amount"=claim."Amount" AND t."BookingDate" BETWEEN claim."Earliest" AND claim."Latest"
                AND t."Description" COLLATE "C"=claim."Reference")<>1 THEN
            RAISE EXCEPTION 'Taxi replacement bank evidence changed or ambiguous' USING ERRCODE='23514';
          END IF;
          NEW."CollectionNumber":=taxora_allocate_journal_number(NEW."OrganizationId",NEW."FiscalYearId",NEW."CollectionReplacementId",5);
          IF NEW."FeeReplacementId" IS NOT NULL THEN
            NEW."FeeNumber":=taxora_allocate_journal_number(NEW."OrganizationId",NEW."FiscalYearId",NEW."FeeReplacementId",5);
          END IF;
          NEW."PayoutNumber":=taxora_allocate_journal_number(NEW."OrganizationId",NEW."FiscalYearId",NEW."PayoutReplacementId",5);
          RETURN NEW;
        END $$;
        CREATE TRIGGER "TR_TaxiJournalReplacements_Admit" BEFORE INSERT ON "TaxiJournalReplacements"
          FOR EACH ROW EXECUTE FUNCTION taxora_taxi_replacement_admit();
        CREATE TRIGGER "TR_TaxiJournalReplacements_Immutable" BEFORE UPDATE OR DELETE ON "TaxiJournalReplacements"
          FOR EACH ROW EXECUTE FUNCTION taxora_journal_immutable();
        CREATE TRIGGER "TR_TaxiJournalReplacements_NoTruncate" BEFORE TRUNCATE ON "TaxiJournalReplacements"
          FOR EACH STATEMENT EXECUTE FUNCTION taxora_journal_immutable();

        CREATE OR REPLACE FUNCTION taxora_taxi_unresolved_period_guard() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          IF OLD."LockedAt" IS NULL AND NEW."LockedAt" IS NOT NULL
            AND EXISTS (SELECT 1 FROM "TaxiJournalReversals" r WHERE r."OrganizationId"=OLD."OrganizationId"
              AND r."FiscalYearId"=OLD."FiscalYearId" AND r."Month"=OLD."Month"
              AND NOT EXISTS (SELECT 1 FROM "TaxiJournalReplacements" p WHERE p."ReservationId"=r."ReservationId")) THEN
            RAISE EXCEPTION 'Unresolved taxi reversal prevents period lock' USING ERRCODE='23514',CONSTRAINT='CK_TaxiReversal_UnresolvedPeriod';
          END IF;
          RETURN NEW;
        END $$;
        """);
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.NotSupportedException("Preserve taxi replacement history.");
}
