using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261213190000_TaxiPayoutReservations")]
public sealed class TaxiPayoutReservations : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE "TaxiPayoutReservations" (
          "Id" uuid NOT NULL,
          "OrganizationId" uuid NOT NULL,
          "IdentityId" uuid NOT NULL,
          "TransactionId" uuid NOT NULL,
          "MappingId" uuid NOT NULL,
          "Amount" numeric NOT NULL,
          "BookingDate" date NOT NULL,
          "Earliest" date NOT NULL,
          "Latest" date NOT NULL,
          "Reference" character varying(500) COLLATE "C" NOT NULL,
          "ReservedBy" uuid NOT NULL,
          "ReservedAt" timestamp with time zone NOT NULL,
          "ReleasedBy" uuid,
          "ReleasedAt" timestamp with time zone,
          CONSTRAINT "PK_TaxiPayoutReservations" PRIMARY KEY ("Id"),
          CONSTRAINT "FK_TaxiPayoutReservations_Organization" FOREIGN KEY ("OrganizationId") REFERENCES "Organizations" ("Id") ON DELETE RESTRICT,
          CONSTRAINT "FK_TaxiPayoutReservations_Identity" FOREIGN KEY ("IdentityId") REFERENCES "TaxiIncomeIdentities" ("Id") ON DELETE RESTRICT,
          CONSTRAINT "FK_TaxiPayoutReservations_Transaction" FOREIGN KEY ("TransactionId") REFERENCES "BankImportTransactions" ("Id") ON DELETE RESTRICT,
          CONSTRAINT "FK_TaxiPayoutReservations_Mapping" FOREIGN KEY ("MappingId") REFERENCES "BankLedgerMappings" ("Id") ON DELETE RESTRICT,
          CONSTRAINT "FK_TaxiPayoutReservations_Actor" FOREIGN KEY ("ReservedBy") REFERENCES "Users" ("Id") ON DELETE RESTRICT,
          CONSTRAINT "FK_TaxiPayoutReservations_ReleaseActor" FOREIGN KEY ("ReleasedBy") REFERENCES "Users" ("Id") ON DELETE RESTRICT,
          CONSTRAINT "CK_TaxiPayoutReservations_Identity" CHECK ("Id" <> '00000000-0000-0000-0000-000000000000'),
          CONSTRAINT "CK_TaxiPayoutReservations_Amount" CHECK ("Amount" > 0 AND "Amount" <= 9999999999999999.99 AND "Amount" = trunc("Amount",2)),
          CONSTRAINT "CK_TaxiPayoutReservations_Date" CHECK ("Earliest" > DATE '0001-01-01' AND "Latest" - "Earliest" BETWEEN 0 AND 31 AND "BookingDate" BETWEEN "Earliest" AND "Latest"),
          CONSTRAINT "CK_TaxiPayoutReservations_Reference" CHECK (length(btrim("Reference")) > 0),
          CONSTRAINT "CK_TaxiPayoutReservations_Release" CHECK (("ReleasedBy" IS NULL AND "ReleasedAt" IS NULL) OR ("ReleasedBy" IS NOT NULL AND "ReleasedAt" IS NOT NULL AND "ReleasedAt" >= "ReservedAt"))
        );
        CREATE UNIQUE INDEX "IX_TaxiPayoutReservations_Identity" ON "TaxiPayoutReservations" ("IdentityId") WHERE "ReleasedAt" IS NULL;
        CREATE UNIQUE INDEX "IX_TaxiPayoutReservations_Transaction" ON "TaxiPayoutReservations" ("TransactionId") WHERE "ReleasedAt" IS NULL;
        CREATE INDEX "IX_TaxiPayoutReservations_Organization" ON "TaxiPayoutReservations" ("OrganizationId");
        CREATE INDEX "IX_TaxiPayoutReservations_Mapping" ON "TaxiPayoutReservations" ("MappingId");
        CREATE INDEX "IX_TaxiPayoutReservations_Actor" ON "TaxiPayoutReservations" ("ReservedBy");
        CREATE INDEX "IX_TaxiPayoutReservations_ReleaseActor" ON "TaxiPayoutReservations" ("ReleasedBy");

        CREATE FUNCTION taxora_taxi_payout_admit() RETURNS trigger LANGUAGE plpgsql AS $$
        DECLARE event_row "TaxiIncomeIdentities"%ROWTYPE;
        BEGIN
          IF NEW."ReleasedAt" IS NOT NULL OR NEW."ReleasedBy" IS NOT NULL OR NOT EXISTS (
              SELECT 1 FROM "OrganizationMembers" WHERE "OrganizationId"=NEW."OrganizationId"
                AND "UserId"=NEW."ReservedBy" AND "Role"='owner') THEN
            RAISE EXCEPTION 'Invalid payout reservation actor' USING ERRCODE='23514';
          END IF;
          SELECT * INTO event_row FROM "TaxiIncomeIdentities" WHERE "Id"=NEW."IdentityId"
            AND "OrganizationId"=NEW."OrganizationId" AND "Kind"=3 FOR UPDATE;
          IF NOT FOUND THEN RAISE EXCEPTION 'Invalid payout identity' USING ERRCODE='23514'; END IF;
          IF event_row."Provider"=0 THEN
            PERFORM 1 FROM "MonthlyReports" WHERE "Id"=event_row."ReportId"
              AND "OrganizationId"=NEW."OrganizationId" AND "Source"='akarnet' FOR UPDATE;
            IF NOT FOUND OR event_row."SourceRevision" IS DISTINCT FROM (
              SELECT "Id" FROM "SourceDocuments" WHERE "OrganizationId"=NEW."OrganizationId"
                AND "MonthlyReportId"=event_row."ReportId"
                AND "ValidationStatus" IN ('pending_review','verified_empty')
              ORDER BY "CreatedAt" DESC,"Id" DESC LIMIT 1) THEN
              RAISE EXCEPTION 'Stale payout source' USING ERRCODE='23514';
            END IF;
          ELSE
            PERFORM 1 FROM "AccountingDocuments" WHERE "Id"=event_row."ReportId"
              AND "OrganizationId"=NEW."OrganizationId" AND "Revision"=event_row."SourceRevision"
              AND "ExcludedAt" IS NULL AND "Status"<>'excluded' AND "AnalysisState"='income_review'
              AND "IncomeStatementJson" IS NOT NULL
              AND "Supplier"=CASE event_row."Provider" WHEN 1 THEN 'Uber' WHEN 2 THEN 'Bolt' END FOR UPDATE;
            IF NOT FOUND THEN RAISE EXCEPTION 'Stale payout source' USING ERRCODE='23514'; END IF;
          END IF;
          -- Shared bank-row write lock coordinates even direct SQL admission with review/link guards.
          UPDATE "BankImportTransactions" SET "RowNumber"="RowNumber" WHERE "Id"=NEW."TransactionId" AND "Amount">0;
          PERFORM 1 FROM "BankImportTransactions" t JOIN "BankImportBatches" b ON b."Id"=t."BatchId"
            JOIN "BankImportAccounts" a ON a."Id"=b."AccountId"
            JOIN "BankLedgerMappings" m ON m."OrganizationId"=a."OrganizationId" AND m."BankAccountId"=a."Id"
            WHERE t."Id"=NEW."TransactionId" AND a."OrganizationId"=NEW."OrganizationId" AND a."Kind"='business'
            AND m."Id"=NEW."MappingId" AND t."Amount"=NEW."Amount" AND t."BookingDate"=NEW."BookingDate"
            AND t."Description" COLLATE "C"=NEW."Reference" FOR UPDATE OF t;
          IF NOT FOUND THEN RAISE EXCEPTION 'Bank evidence changed or outside scope' USING ERRCODE='23514'; END IF;
          IF EXISTS (SELECT 1 FROM "BankTransactionReviews" WHERE "TransactionId"=NEW."TransactionId")
            OR EXISTS (SELECT 1 FROM "BankDocumentLinks" WHERE "TransactionId"=NEW."TransactionId" AND "ReleasedAt" IS NULL)
            OR EXISTS (SELECT 1 FROM "BankSettlementSources" WHERE "TransactionId"=NEW."TransactionId")
            OR (SELECT count(*) FROM "BankImportTransactions" t JOIN "BankImportBatches" b ON b."Id"=t."BatchId"
              JOIN "BankImportAccounts" a ON a."Id"=b."AccountId"
              WHERE a."OrganizationId"=NEW."OrganizationId" AND a."Kind"='business'
              AND t."Amount"=NEW."Amount" AND t."BookingDate" BETWEEN NEW."Earliest" AND NEW."Latest"
              AND t."Description" COLLATE "C"=NEW."Reference") <> 1 THEN
            RAISE EXCEPTION 'Payout bank evidence ambiguous or already in use' USING ERRCODE='23514';
          END IF;
          RETURN NEW;
        END $$;
        CREATE TRIGGER "TR_TaxiPayoutReservations_Admit" BEFORE INSERT ON "TaxiPayoutReservations"
          FOR EACH ROW EXECUTE FUNCTION taxora_taxi_payout_admit();

        CREATE FUNCTION taxora_taxi_payout_release_only() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          IF TG_OP <> 'UPDATE' THEN RAISE EXCEPTION 'Preserve payout reservation history' USING ERRCODE='23514'; END IF;
          IF OLD."ReleasedAt" IS NOT NULL OR NEW."ReleasedAt" IS NULL OR NEW."ReleasedBy" IS NULL
            OR (to_jsonb(NEW)-'ReleasedAt'-'ReleasedBy') IS DISTINCT FROM (to_jsonb(OLD)-'ReleasedAt'-'ReleasedBy')
            OR NOT EXISTS (SELECT 1 FROM "OrganizationMembers" WHERE "OrganizationId"=OLD."OrganizationId"
              AND "UserId"=NEW."ReleasedBy" AND "Role"='owner') THEN
            RAISE EXCEPTION 'Only an audited owner release is allowed' USING ERRCODE='23514';
          END IF;
          RETURN NEW;
        END $$;
        CREATE TRIGGER "TR_TaxiPayoutReservations_ReleaseOnly" BEFORE UPDATE OR DELETE ON "TaxiPayoutReservations"
          FOR EACH ROW EXECUTE FUNCTION taxora_taxi_payout_release_only();
        CREATE TRIGGER "TR_TaxiPayoutReservations_NoTruncate" BEFORE TRUNCATE ON "TaxiPayoutReservations"
          FOR EACH STATEMENT EXECUTE FUNCTION taxora_taxi_payout_release_only();

        CREATE FUNCTION taxora_taxi_bank_claim_guard() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          -- A write lock (not just SELECT) makes concurrent serializable
          -- admission/review attempts retry instead of using stale snapshots.
          IF EXISTS (SELECT 1 FROM "BankImportTransactions" WHERE "Id"=NEW."TransactionId" AND "Amount">0) THEN
            UPDATE "BankImportTransactions" SET "RowNumber"="RowNumber" WHERE "Id"=NEW."TransactionId";
            IF EXISTS (SELECT 1 FROM "TaxiPayoutReservations" WHERE "TransactionId"=NEW."TransactionId" AND "ReleasedAt" IS NULL) THEN
              RAISE EXCEPTION 'Active taxi payout reservation' USING ERRCODE='23514',CONSTRAINT='CK_TaxiPayoutReservation_BankGuard';
            END IF;
          END IF;
          RETURN NEW;
        END $$;
        CREATE TRIGGER "TR_TaxiPayoutReservations_ReviewGuard" BEFORE INSERT ON "BankTransactionReviews"
          FOR EACH ROW EXECUTE FUNCTION taxora_taxi_bank_claim_guard();
        CREATE TRIGGER "TR_TaxiPayoutReservations_LinkGuard" BEFORE INSERT ON "BankDocumentLinks"
          FOR EACH ROW EXECUTE FUNCTION taxora_taxi_bank_claim_guard();
        CREATE TRIGGER "TR_TaxiPayoutReservations_SettlementGuard" BEFORE INSERT ON "BankSettlementSources"
          FOR EACH ROW EXECUTE FUNCTION taxora_taxi_bank_claim_guard();
        """);
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.NotSupportedException("Preserve payout reservation history.");
}
