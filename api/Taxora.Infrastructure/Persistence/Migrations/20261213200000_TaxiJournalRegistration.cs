using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

// Internal typed storage, just like the shared registration-number registry.
// One immutable row registers the entire settlement; lines are deterministic
// projections, not a second editable ledger or an expense allocation.
[DbContext(typeof(TaxoraDb))]
[Migration("20261213200000_TaxiJournalRegistration")]
public sealed class TaxiJournalRegistration : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE "TaxiJournalSettlements" (
          "ReservationId" uuid PRIMARY KEY REFERENCES "TaxiPayoutReservations" ("Id") ON DELETE RESTRICT,
          "OrganizationId" uuid NOT NULL,
          "FiscalYearId" uuid NOT NULL,
          "FiscalYear" integer NOT NULL,
          "Month" integer NOT NULL,
          "PeriodRevision" uuid NOT NULL,
          "ProfileId" uuid NOT NULL REFERENCES "OrganizationAccountingProfiles" ("Id") ON DELETE RESTRICT,
          "ReportId" uuid NOT NULL REFERENCES "AccountingDocuments" ("Id") ON DELETE RESTRICT,
          "SourceRevision" uuid NOT NULL,
          "CollectionId" uuid NOT NULL UNIQUE REFERENCES "TaxiIncomeIdentities" ("Id") ON DELETE RESTRICT,
          "FeeId" uuid UNIQUE REFERENCES "TaxiIncomeIdentities" ("Id") ON DELETE RESTRICT,
          "PayoutId" uuid NOT NULL UNIQUE REFERENCES "TaxiIncomeIdentities" ("Id") ON DELETE RESTRICT,
          "CollectionDate" date NOT NULL,
          "FeeDate" date,
          "PayoutDate" date NOT NULL,
          "Gross" numeric NOT NULL,
          "OutputVat" numeric NOT NULL,
          "Fee" numeric NOT NULL,
          "InputVat" numeric NOT NULL,
          "NetPayout" numeric NOT NULL,
          "SalesAccount" varchar(4) NOT NULL,
          "FeeAccount" varchar(4),
          "ClearingAccount" varchar(4) NOT NULL,
          "BankAccount" varchar(4) NOT NULL,
          "CollectionNumber" bigint NOT NULL DEFAULT 0,
          "FeeNumber" bigint,
          "PayoutNumber" bigint NOT NULL DEFAULT 0,
          "RegisteredBy" uuid NOT NULL REFERENCES "Users" ("Id") ON DELETE RESTRICT,
          "RegisteredAt" timestamptz NOT NULL,
          UNIQUE ("OrganizationId","FiscalYearId","Month"),
          UNIQUE ("OrganizationId","ReportId"),
          FOREIGN KEY ("OrganizationId","FiscalYearId","Month","PeriodRevision")
            REFERENCES "FiscalPeriods" ("OrganizationId","FiscalYearId","Month","OpenRevision") ON DELETE RESTRICT,
          CHECK ("FiscalYear" BETWEEN 1 AND 9999 AND "Month" BETWEEN 1 AND 12
            AND EXTRACT(YEAR FROM "CollectionDate")="FiscalYear" AND EXTRACT(MONTH FROM "CollectionDate")="Month"
            AND EXTRACT(YEAR FROM "PayoutDate")="FiscalYear" AND EXTRACT(MONTH FROM "PayoutDate")="Month"
            AND "PayoutDate">="CollectionDate"),
          CHECK ("Gross">0 AND "Gross"<=99999999999999.99 AND "Gross"=trunc("Gross",2)
            AND "OutputVat">0 AND "OutputVat"<"Gross" AND "OutputVat"=round("Gross"*6/106,2)
            AND "Fee">=0 AND "Fee"=trunc("Fee",2) AND "InputVat"=round("Fee"/5,2)
            AND "NetPayout">0 AND "NetPayout"=trunc("NetPayout",2) AND "Gross"="Fee"+"NetPayout"),
          CHECK ("SalesAccount" ~ '^3[0-9]{3}$' AND "ClearingAccount" ~ '^15[0-9]{2}$' AND "BankAccount" ~ '^193[0-9]$'),
          CHECK (("Fee"=0 AND "FeeId" IS NULL AND "FeeDate" IS NULL AND "FeeAccount" IS NULL AND "FeeNumber" IS NULL)
            OR ("Fee">0 AND "InputVat">0 AND "InputVat"<"Fee" AND "FeeId" IS NOT NULL AND "FeeDate" IS NOT NULL
              AND "FeeDate" BETWEEN "CollectionDate" AND "PayoutDate" AND "FeeAccount" IS NOT NULL
              AND "FeeAccount" ~ '^[4567][0-9]{3}$' AND "FeeNumber" IS NOT NULL AND "FeeNumber"="CollectionNumber"+1)),
          CHECK ("CollectionNumber">0 AND "PayoutNumber"=COALESCE("FeeNumber","CollectionNumber")+1)
        );
        CREATE VIEW "TaxiJournalEntries" AS
          SELECT s."OrganizationId",s."FiscalYearId",s."FiscalYear",s."Month",s."ReportId" AS "DocumentId",
            s."SourceRevision" AS "DocumentRevision",s."RegisteredBy",s."RegisteredAt",
            v."Id",v."RegistrationNumber",v."AccountingDate",v."Description",v."Total"
          FROM "TaxiJournalSettlements" s
          CROSS JOIN LATERAL (VALUES
            (s."CollectionId",s."CollectionNumber",s."CollectionDate",'Taxiintäkt – förmedlad betalning',s."Gross"),
            (s."FeeId",s."FeeNumber",s."FeeDate",'Taxiintäkt – avräknad avgift',s."Fee"),
            (s."PayoutId",s."PayoutNumber",s."PayoutDate",'Taxiintäkt – bankutbetalning',s."NetPayout")
          ) v("Id","RegistrationNumber","AccountingDate","Description","Total") WHERE v."Id" IS NOT NULL;
        CREATE VIEW "TaxiJournalEntryLines" AS
          SELECT s."OrganizationId",v."EntryId",v."LineNumber",v."Account",v."Side",v."Amount"
          FROM "TaxiJournalSettlements" s CROSS JOIN LATERAL (VALUES
            (s."CollectionId",1,s."ClearingAccount",0,s."Gross"),
            (s."CollectionId",2,s."SalesAccount",1,s."Gross"-s."OutputVat"),
            (s."CollectionId",3,'2631',1,s."OutputVat"),
            (s."FeeId",1,s."FeeAccount",0,s."Fee"-s."InputVat"),
            (s."FeeId",2,'2641',0,s."InputVat"),
            (s."FeeId",3,s."ClearingAccount",1,s."Fee"),
            (s."PayoutId",1,s."BankAccount",0,s."NetPayout"),
            (s."PayoutId",2,s."ClearingAccount",1,s."NetPayout")
          ) v("EntryId","LineNumber","Account","Side","Amount") WHERE v."EntryId" IS NOT NULL;

        ALTER TABLE "JournalRegistrationNumbers" DROP CONSTRAINT "CK_JournalRegistrationNumbers_Kind";
        ALTER TABLE "JournalRegistrationNumbers" ADD CONSTRAINT "CK_JournalRegistrationNumbers_Kind" CHECK ("Kind" IN (0,1,2,3));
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
                  AND t."RegistrationNumber" = NEW."RegistrationNumber" AND t."Id" = NEW."EntryId")) THEN
            RAISE EXCEPTION 'Journal number must reference a registered entry' USING ERRCODE = '23514';
          END IF;
          RETURN NULL;
        END $$;

        CREATE FUNCTION taxora_taxi_journal_admit() RETURNS trigger LANGUAGE plpgsql AS $$
        DECLARE claim "TaxiPayoutReservations"%ROWTYPE; event_row "TaxiIncomeIdentities"%ROWTYPE;
          y integer; profile "OrganizationAccountingProfiles"%ROWTYPE; doc "AccountingDocuments"%ROWTYPE; month_start date;
        BEGIN
          IF current_setting('transaction_isolation') <> 'serializable' OR NEW."CollectionNumber"<>0
            OR NEW."FeeNumber" IS NOT NULL OR NEW."PayoutNumber"<>0 THEN
            RAISE EXCEPTION 'Taxi admission requires serializable transaction and database numbers' USING ERRCODE='23514';
          END IF;
          IF NOT EXISTS (SELECT 1 FROM "OrganizationMembers" WHERE "OrganizationId"=NEW."OrganizationId"
            AND "UserId"=NEW."RegisteredBy" AND "Role"='owner') THEN
            RAISE EXCEPTION 'Taxi journal requires owner' USING ERRCODE='23514';
          END IF;
          UPDATE "FiscalYears" SET "Year"="Year" WHERE "OrganizationId"=NEW."OrganizationId" AND "Id"=NEW."FiscalYearId" RETURNING "Year" INTO y;
          IF NOT FOUND OR y<>NEW."FiscalYear" THEN RAISE EXCEPTION 'Invalid fiscal year' USING ERRCODE='23514'; END IF;
          UPDATE "FiscalPeriods" SET "Revision"="Revision" WHERE "OrganizationId"=NEW."OrganizationId"
            AND "FiscalYearId"=NEW."FiscalYearId" AND "Month"=NEW."Month" AND "Revision"=NEW."PeriodRevision"
            AND "OpenRevision"=NEW."PeriodRevision" AND "LockedAt" IS NULL;
          IF NOT FOUND THEN RAISE EXCEPTION 'Taxi journal period stale or locked' USING ERRCODE='23514'; END IF;
          SELECT * INTO profile FROM "OrganizationAccountingProfiles" WHERE "OrganizationId"=NEW."OrganizationId"
            AND "FiscalYearId"=NEW."FiscalYearId" ORDER BY "Version" DESC LIMIT 1;
          IF NOT FOUND OR profile."Id"<>NEW."ProfileId" OR profile."Method"<>1 OR profile."VatRegistration"<>1
            OR profile."VatPeriod"=0 OR profile."AttestedAt">NEW."RegisteredAt" THEN
            RAISE EXCEPTION 'Unverified current cash/VAT profile' USING ERRCODE='23514';
          END IF;
          month_start:=make_date(y,NEW."Month",1);
          IF NEW."PayoutDate"> (NEW."RegisteredAt" AT TIME ZONE 'Europe/Stockholm')::date THEN
            RAISE EXCEPTION 'Future payout' USING ERRCODE='23514';
          END IF;
          SELECT * INTO claim FROM "TaxiPayoutReservations" WHERE "Id"=NEW."ReservationId"
            AND "OrganizationId"=NEW."OrganizationId" AND "ReleasedAt" IS NULL FOR UPDATE;
          IF NOT FOUND OR claim."IdentityId"<>NEW."PayoutId" OR claim."Amount"<>NEW."NetPayout"
            OR claim."BookingDate"<>NEW."PayoutDate" OR claim."ReservedAt">NEW."RegisteredAt" THEN
            RAISE EXCEPTION 'Invalid payout reservation' USING ERRCODE='23514';
          END IF;
          SELECT * INTO event_row FROM "TaxiIncomeIdentities" WHERE "Id"=NEW."PayoutId"
            AND "OrganizationId"=NEW."OrganizationId" AND "Kind"=3 AND "Provider" IN (1,2)
            AND "ReportId"=NEW."ReportId" AND "SourceRevision"=NEW."SourceRevision";
          IF NOT FOUND OR NOT EXISTS (SELECT 1 FROM "TaxiIncomeIdentities" i WHERE i."Id"=NEW."CollectionId"
            AND i."OrganizationId"=NEW."OrganizationId" AND i."ReportId"=NEW."ReportId" AND i."SourceRevision"=NEW."SourceRevision"
            AND i."Provider"=event_row."Provider" AND i."ProviderAccountKey"=event_row."ProviderAccountKey" AND i."Kind"=1)
            OR (NEW."FeeId" IS NOT NULL AND NOT EXISTS (SELECT 1 FROM "TaxiIncomeIdentities" i WHERE i."Id"=NEW."FeeId"
            AND i."OrganizationId"=NEW."OrganizationId" AND i."ReportId"=NEW."ReportId" AND i."SourceRevision"=NEW."SourceRevision"
            AND i."Provider"=event_row."Provider" AND i."ProviderAccountKey"=event_row."ProviderAccountKey" AND i."Kind"=2)) THEN
            RAISE EXCEPTION 'Missing scoped taxi event identities' USING ERRCODE='23514';
          END IF;
          UPDATE "AccountingDocuments" SET "Revision"="Revision" WHERE "OrganizationId"=NEW."OrganizationId"
            AND "Id"=NEW."ReportId" AND "Revision"=NEW."SourceRevision" AND "Period"=month_start
            AND "Status"<>'excluded' AND "ExcludedAt" IS NULL AND "AnalysisState"='income_review' AND "Currency"='SEK'
            AND "IncomeStatementJson" IS NOT NULL AND "PostingJson" IS NULL AND "ReviewedAt" IS NULL
            AND "Supplier"=CASE event_row."Provider" WHEN 1 THEN 'Uber' WHEN 2 THEN 'Bolt' END RETURNING * INTO doc;
          IF NOT FOUND OR EXISTS (SELECT 1 FROM "JournalEntries" WHERE "OrganizationId"=NEW."OrganizationId" AND "DocumentId"=NEW."ReportId")
            OR EXISTS (SELECT 1 FROM "MonthlyReports" WHERE "OrganizationId"=NEW."OrganizationId" AND "Period"=month_start)
            OR EXISTS (SELECT 1 FROM "AccountingDocuments" d WHERE d."OrganizationId"=NEW."OrganizationId"
              AND d."Period"=month_start AND d."Id"<>NEW."ReportId" AND (d."IncomeStatementJson" IS NOT NULL
                OR d."AnalysisState" IN ('income_review','manual_akarnet'))) THEN
            RAISE EXCEPTION 'Source changed or possible overlapping recognition' USING ERRCODE='23514';
          END IF;
          UPDATE "BankImportTransactions" SET "RowNumber"="RowNumber" WHERE "Id"=claim."TransactionId";
          PERFORM 1 FROM "BankImportTransactions" t JOIN "BankImportBatches" b ON b."Id"=t."BatchId"
            JOIN "BankImportAccounts" a ON a."Id"=b."AccountId"
            JOIN "BankLedgerMappings" m ON m."BankAccountId"=a."Id" AND m."OrganizationId"=a."OrganizationId"
            WHERE t."Id"=claim."TransactionId" AND a."OrganizationId"=NEW."OrganizationId" AND a."Kind"='business'
            AND m."Id"=claim."MappingId" AND m."LedgerAccount"=NEW."BankAccount" AND t."Amount"=claim."Amount"
            AND t."BookingDate"=claim."BookingDate" AND t."Description" COLLATE "C"=claim."Reference";
          IF NOT FOUND OR EXISTS (SELECT 1 FROM "BankTransactionReviews" WHERE "TransactionId"=claim."TransactionId")
            OR EXISTS (SELECT 1 FROM "BankDocumentLinks" WHERE "TransactionId"=claim."TransactionId" AND "ReleasedAt" IS NULL)
            OR EXISTS (SELECT 1 FROM "BankSettlementSources" WHERE "TransactionId"=claim."TransactionId")
            OR (SELECT count(*) FROM "BankImportTransactions" t JOIN "BankImportBatches" b ON b."Id"=t."BatchId"
                JOIN "BankImportAccounts" a ON a."Id"=b."AccountId" WHERE a."OrganizationId"=NEW."OrganizationId"
                AND a."Kind"='business' AND t."Amount"=claim."Amount" AND t."BookingDate" BETWEEN claim."Earliest" AND claim."Latest"
                AND t."Description" COLLATE "C"=claim."Reference")<>1 THEN
            RAISE EXCEPTION 'Taxi bank evidence changed or ambiguous' USING ERRCODE='23514';
          END IF;
          NEW."CollectionNumber":=taxora_allocate_journal_number(NEW."OrganizationId",NEW."FiscalYearId",NEW."CollectionId",3);
          IF NEW."FeeId" IS NOT NULL THEN
            NEW."FeeNumber":=taxora_allocate_journal_number(NEW."OrganizationId",NEW."FiscalYearId",NEW."FeeId",3);
          END IF;
          NEW."PayoutNumber":=taxora_allocate_journal_number(NEW."OrganizationId",NEW."FiscalYearId",NEW."PayoutId",3);
          RETURN NEW;
        END $$;
        CREATE TRIGGER "TR_TaxiJournalSettlements_Admit" BEFORE INSERT ON "TaxiJournalSettlements"
          FOR EACH ROW EXECUTE FUNCTION taxora_taxi_journal_admit();
        CREATE TRIGGER "TR_TaxiJournalSettlements_Immutable" BEFORE UPDATE OR DELETE ON "TaxiJournalSettlements"
          FOR EACH ROW EXECUTE FUNCTION taxora_journal_immutable();
        CREATE TRIGGER "TR_TaxiJournalSettlements_NoTruncate" BEFORE TRUNCATE ON "TaxiJournalSettlements"
          FOR EACH STATEMENT EXECUTE FUNCTION taxora_journal_immutable();

        -- Protect the source revision of a registered settlement from legacy
        -- editing/removal paths. Other documents and no-op updates are unchanged.
        CREATE FUNCTION taxora_taxi_registered_source_guard() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          IF EXISTS (SELECT 1 FROM "TaxiJournalSettlements" WHERE "ReportId"=OLD."Id" AND "OrganizationId"=OLD."OrganizationId") THEN
            IF TG_OP='DELETE' THEN
              RAISE EXCEPTION 'Registered taxi source requires audited correction' USING ERRCODE='23514';
            END IF;
            IF ROW(NEW."Id",NEW."OrganizationId",NEW."Revision",NEW."Period",NEW."Supplier",NEW."IncomeStatementJson",
              NEW."Status",NEW."ExcludedAt",NEW."PostingJson",NEW."ReviewedAt",NEW."ObjectKey",NEW."Sha256",NEW."ByteLength",
              NEW."AnalysisState",NEW."Currency")
              IS DISTINCT FROM ROW(OLD."Id",OLD."OrganizationId",OLD."Revision",OLD."Period",OLD."Supplier",OLD."IncomeStatementJson",
              OLD."Status",OLD."ExcludedAt",OLD."PostingJson",OLD."ReviewedAt",OLD."ObjectKey",OLD."Sha256",OLD."ByteLength",
              OLD."AnalysisState",OLD."Currency") THEN
              RAISE EXCEPTION 'Registered taxi source requires audited correction' USING ERRCODE='23514';
            END IF;
          END IF;
          IF TG_OP='DELETE' THEN RETURN OLD; END IF;
          RETURN NEW;
        END $$;
        CREATE TRIGGER "TR_TaxiJournalSettlements_SourceGuard" BEFORE UPDATE OR DELETE ON "AccountingDocuments"
          FOR EACH ROW EXECUTE FUNCTION taxora_taxi_registered_source_guard();

        CREATE FUNCTION taxora_taxi_legacy_journal_guard() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          IF EXISTS (SELECT 1 FROM "TaxiJournalSettlements" WHERE "ReportId"=NEW."DocumentId" AND "OrganizationId"=NEW."OrganizationId") THEN
            RAISE EXCEPTION 'Taxi source already registered' USING ERRCODE='23514';
          END IF;
          RETURN NEW;
        END $$;
        CREATE TRIGGER "TR_TaxiJournalSettlements_LegacyJournalGuard" BEFORE INSERT ON "JournalEntries"
          FOR EACH ROW EXECUTE FUNCTION taxora_taxi_legacy_journal_guard();
        CREATE OR REPLACE FUNCTION taxora_taxi_payout_release_only() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          IF TG_OP <> 'UPDATE' THEN RAISE EXCEPTION 'Preserve payout reservation history' USING ERRCODE='23514'; END IF;
          IF EXISTS (SELECT 1 FROM "TaxiJournalSettlements" WHERE "ReservationId"=OLD."Id")
            OR OLD."ReleasedAt" IS NOT NULL OR NEW."ReleasedAt" IS NULL OR NEW."ReleasedBy" IS NULL
            OR (to_jsonb(NEW)-'ReleasedAt'-'ReleasedBy') IS DISTINCT FROM (to_jsonb(OLD)-'ReleasedAt'-'ReleasedBy')
            OR NOT EXISTS (SELECT 1 FROM "OrganizationMembers" WHERE "OrganizationId"=OLD."OrganizationId"
              AND "UserId"=NEW."ReleasedBy" AND "Role"='owner') THEN
            RAISE EXCEPTION 'Only an audited owner release is allowed' USING ERRCODE='23514';
          END IF;
          RETURN NEW;
        END $$;
        CREATE OR REPLACE FUNCTION taxora_accounting_profile_admit() RETURNS trigger LANGUAGE plpgsql AS $$
        DECLARE prior_version integer; prior_at timestamptz;
        BEGIN
          UPDATE "FiscalYears" SET "Year" = "Year"
          WHERE "OrganizationId" = NEW."OrganizationId" AND "Id" = NEW."FiscalYearId";
          IF NOT FOUND THEN RAISE EXCEPTION 'Unknown profile fiscal year' USING ERRCODE = '23514'; END IF;
          IF NOT EXISTS (SELECT 1 FROM "OrganizationMembers" WHERE "OrganizationId" = NEW."OrganizationId"
              AND "UserId" = NEW."AttestedBy" AND "Role" = 'owner') THEN
            RAISE EXCEPTION 'Profile requires owner' USING ERRCODE = '23514';
          END IF;
          IF EXISTS (SELECT 1 FROM "TaxiJournalSettlements" WHERE "OrganizationId"=NEW."OrganizationId" AND "FiscalYearId"=NEW."FiscalYearId")
             OR EXISTS (SELECT 1 FROM "FiscalPeriods" WHERE "OrganizationId" = NEW."OrganizationId"
              AND "FiscalYearId" = NEW."FiscalYearId" AND "LockedAt" IS NOT NULL)
             OR EXISTS (SELECT 1 FROM "JournalEntries" WHERE "OrganizationId" = NEW."OrganizationId"
              AND "FiscalYearId" = NEW."FiscalYearId") THEN
            RAISE EXCEPTION 'Profile change requires separate historical review' USING ERRCODE = '23514';
          END IF;
          SELECT "Version","AttestedAt" INTO prior_version,prior_at FROM "OrganizationAccountingProfiles"
            WHERE "OrganizationId" = NEW."OrganizationId" AND "FiscalYearId" = NEW."FiscalYearId"
            ORDER BY "Version" DESC LIMIT 1;
          IF NEW."Version" <> COALESCE(prior_version,0) + 1 OR
              (prior_at IS NOT NULL AND NEW."AttestedAt" < prior_at) THEN
            RAISE EXCEPTION 'Stale accounting profile' USING ERRCODE = '23514';
          END IF;
          RETURN NEW;
        END $$;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.NotSupportedException("Preserve registered taxi journal history.");
}
