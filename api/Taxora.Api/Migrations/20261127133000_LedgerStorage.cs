using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

// SQL-owned ledger schema: invariants live in PostgreSQL, not in mutable EF entities.
// No existing suggestions are migrated into the journal.
[DbContext(typeof(TaxoraDb))]
[Migration("20261127133000_LedgerStorage")]
public sealed class LedgerStorage : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE "LedgerFiscalYears" (
            "OrganizationId" uuid NOT NULL REFERENCES "Organizations" ("Id") ON DELETE RESTRICT,
            "Year" integer NOT NULL CHECK ("Year" BETWEEN 1900 AND 9999),
            "ChartVersion" varchar(64) NOT NULL CHECK (length(trim("ChartVersion")) > 0),
            "LockedThrough" date NULL,
            "CreatedAt" timestamptz NOT NULL DEFAULT now(),
            PRIMARY KEY ("OrganizationId", "Year"),
            CHECK ("LockedThrough" IS NULL OR EXTRACT(YEAR FROM "LockedThrough") = "Year")
        );
        CREATE TABLE "LedgerAccounts" (
            "OrganizationId" uuid NOT NULL,
            "Year" integer NOT NULL,
            "Code" varchar(4) NOT NULL CHECK ("Code" ~ '^[1-8][0-9]{3}$'),
            "Name" varchar(160) NOT NULL CHECK (length(trim("Name")) > 0),
            PRIMARY KEY ("OrganizationId", "Year", "Code"),
            FOREIGN KEY ("OrganizationId", "Year") REFERENCES "LedgerFiscalYears" ON DELETE RESTRICT
        );
        CREATE TABLE "LedgerVouchers" (
            "Id" uuid PRIMARY KEY,
            "OrganizationId" uuid NOT NULL,
            "Year" integer NOT NULL,
            "Number" bigint NOT NULL CHECK ("Number" > 0),
            "PostingDate" date NOT NULL,
            "DocumentDate" date NOT NULL,
            "DocumentId" uuid NOT NULL REFERENCES "AccountingDocuments" ("Id") ON DELETE RESTRICT,
            "DocumentRevision" uuid NOT NULL,
            "SourceSha256" varchar(64) NOT NULL CHECK ("SourceSha256" ~ '^[A-Fa-f0-9]{64}$'),
            "RuleVersion" varchar(64) NOT NULL CHECK (length(trim("RuleVersion")) > 0),
            "PostedByUserId" uuid NOT NULL REFERENCES "Users" ("Id") ON DELETE RESTRICT,
            "PostedAt" timestamptz NOT NULL DEFAULT now(),
            "Evidence" jsonb NOT NULL CHECK (jsonb_typeof("Evidence") = 'object' AND "Evidence" <> '{}'::jsonb),
            "Sealed" boolean NOT NULL DEFAULT false,
            UNIQUE ("OrganizationId", "Year", "Number"),
            UNIQUE ("OrganizationId", "Year", "Id"),
            UNIQUE ("DocumentId"),
            FOREIGN KEY ("OrganizationId", "Year") REFERENCES "LedgerFiscalYears" ON DELETE RESTRICT,
            CHECK (EXTRACT(YEAR FROM "PostingDate") = "Year"),
            CHECK (EXTRACT(YEAR FROM "DocumentDate") = "Year" AND "DocumentDate" <= "PostingDate")
        );
        CREATE INDEX "IX_LedgerVouchers_Date" ON "LedgerVouchers" ("OrganizationId", "Year", "PostingDate", "Number");
        CREATE TABLE "LedgerVoucherLines" (
            "OrganizationId" uuid NOT NULL,
            "Year" integer NOT NULL,
            "VoucherId" uuid NOT NULL,
            "LineNumber" integer NOT NULL CHECK ("LineNumber" > 0),
            "Account" varchar(4) NOT NULL,
            -- Unconstrained numeric avoids silently rounding extra fractional digits.
            "Debit" numeric NOT NULL,
            "Credit" numeric NOT NULL,
            PRIMARY KEY ("VoucherId", "LineNumber"),
            FOREIGN KEY ("OrganizationId", "Year", "VoucherId") REFERENCES "LedgerVouchers" ("OrganizationId", "Year", "Id") ON DELETE RESTRICT,
            FOREIGN KEY ("OrganizationId", "Year", "Account") REFERENCES "LedgerAccounts" ON DELETE RESTRICT,
            CHECK ("Debit" BETWEEN 0 AND 9999999999999999 AND "Credit" BETWEEN 0 AND 9999999999999999),
            CHECK (scale("Debit") <= 2 AND scale("Credit") <= 2),
            CHECK (("Debit" > 0 AND "Credit" = 0) OR ("Credit" > 0 AND "Debit" = 0))
        );
        CREATE INDEX "IX_LedgerVoucherLines_Account" ON "LedgerVoucherLines" ("OrganizationId", "Year", "Account");

        CREATE FUNCTION taxora_ledger_year_guard() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
            IF TG_OP = 'DELETE' THEN
                RAISE EXCEPTION 'ledger_year_immutable' USING ERRCODE = '23514';
            END IF;
            IF (to_jsonb(NEW) - 'LockedThrough') IS DISTINCT FROM (to_jsonb(OLD) - 'LockedThrough')
               OR (OLD."LockedThrough" IS NOT NULL AND
                   (NEW."LockedThrough" IS NULL OR NEW."LockedThrough" < OLD."LockedThrough")) THEN
                RAISE EXCEPTION 'ledger_year_immutable' USING ERRCODE = '23514';
            END IF;
            RETURN NEW;
        END $$;
        CREATE TRIGGER ledger_year_guard BEFORE UPDATE OR DELETE ON "LedgerFiscalYears"
            FOR EACH ROW EXECUTE FUNCTION taxora_ledger_year_guard();

        CREATE FUNCTION taxora_ledger_immutable() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
            RAISE EXCEPTION 'ledger_immutable' USING ERRCODE = '23514';
        END $$;
        CREATE TRIGGER ledger_account_immutable BEFORE UPDATE OR DELETE ON "LedgerAccounts"
            FOR EACH ROW EXECUTE FUNCTION taxora_ledger_immutable();
        CREATE TRIGGER ledger_line_immutable BEFORE UPDATE OR DELETE ON "LedgerVoucherLines"
            FOR EACH ROW EXECUTE FUNCTION taxora_ledger_immutable();

        CREATE FUNCTION taxora_ledger_header_guard() RETURNS trigger LANGUAGE plpgsql AS $$
        DECLARE
            year_row "LedgerFiscalYears"%ROWTYPE;
            doc "AccountingDocuments"%ROWTYPE;
        BEGIN
            IF TG_OP = 'DELETE' THEN
                RAISE EXCEPTION 'ledger_immutable' USING ERRCODE = '23514';
            ELSIF TG_OP = 'UPDATE' THEN
                IF OLD."Sealed" OR NOT NEW."Sealed" OR
                    (to_jsonb(NEW) - 'Sealed') IS DISTINCT FROM (to_jsonb(OLD) - 'Sealed') THEN
                    RAISE EXCEPTION 'ledger_immutable' USING ERRCODE = '23514';
                END IF;
                RETURN NEW;
            END IF;
            IF NEW."Sealed" THEN
                RAISE EXCEPTION 'ledger_insert_unsealed' USING ERRCODE = '23514';
            END IF;
            -- Same-year writes and period locking serialize on this row.
            SELECT * INTO year_row FROM "LedgerFiscalYears"
                WHERE "OrganizationId" = NEW."OrganizationId" AND "Year" = NEW."Year" FOR UPDATE;
            IF NOT FOUND THEN
                RAISE EXCEPTION 'ledger_year_missing' USING ERRCODE = '23514';
            END IF;
            IF year_row."LockedThrough" IS NOT NULL AND NEW."PostingDate" <= year_row."LockedThrough" THEN
                RAISE EXCEPTION 'ledger_period_locked' USING ERRCODE = '23514';
            END IF;
            SELECT * INTO doc FROM "AccountingDocuments" WHERE "Id" = NEW."DocumentId" FOR UPDATE;
            IF NOT FOUND OR doc."OrganizationId" IS DISTINCT FROM NEW."OrganizationId"
                OR doc."Revision" IS DISTINCT FROM NEW."DocumentRevision"
                OR doc."Sha256" IS DISTINCT FROM NEW."SourceSha256"
                OR doc."ExcludedAt" IS NOT NULL OR doc."Kind" <> 'receipt' THEN
                RAISE EXCEPTION 'ledger_source_mismatch' USING ERRCODE = '23514';
            END IF;
            IF NOT EXISTS (SELECT 1 FROM "OrganizationMembers" m
                WHERE m."OrganizationId" = NEW."OrganizationId" AND m."UserId" = NEW."PostedByUserId"
                AND m."Role" = 'owner') THEN
                RAISE EXCEPTION 'ledger_owner_required' USING ERRCODE = '23514';
            END IF;
            RETURN NEW;
        END $$;
        CREATE TRIGGER ledger_header_guard BEFORE INSERT OR UPDATE OR DELETE ON "LedgerVouchers"
            FOR EACH ROW EXECUTE FUNCTION taxora_ledger_header_guard();

        CREATE FUNCTION taxora_ledger_line_guard() RETURNS trigger LANGUAGE plpgsql AS $$
        DECLARE sealed boolean;
        BEGIN
            SELECT "Sealed" INTO sealed FROM "LedgerVouchers"
                WHERE "Id" = NEW."VoucherId" AND "OrganizationId" = NEW."OrganizationId"
                  AND "Year" = NEW."Year" FOR UPDATE;
            IF NOT FOUND OR sealed THEN
                RAISE EXCEPTION 'ledger_voucher_not_open' USING ERRCODE = '23514';
            END IF;
            RETURN NEW;
        END $$;
        CREATE TRIGGER ledger_line_guard BEFORE INSERT ON "LedgerVoucherLines"
            FOR EACH ROW EXECUTE FUNCTION taxora_ledger_line_guard();

        CREATE FUNCTION taxora_ledger_require_balanced() RETURNS trigger LANGUAGE plpgsql AS $$
        DECLARE sealed boolean; line_count bigint; balance numeric;
        BEGIN
            SELECT "Sealed" INTO sealed FROM "LedgerVouchers" WHERE "Id" = NEW."Id";
            SELECT count(*), coalesce(sum("Debit" - "Credit"), 0) INTO line_count, balance
                FROM "LedgerVoucherLines" WHERE "VoucherId" = NEW."Id";
            IF sealed IS DISTINCT FROM true OR line_count < 2 OR balance <> 0 THEN
                RAISE EXCEPTION 'ledger_unsealed_or_unbalanced' USING ERRCODE = '23514';
            END IF;
            RETURN NULL;
        END $$;
        -- A voucher MUST be sealed and balanced before commit. No persisted half-vouchers.
        CREATE CONSTRAINT TRIGGER ledger_require_balanced AFTER INSERT ON "LedgerVouchers"
            DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION taxora_ledger_require_balanced();

        CREATE FUNCTION taxora_ledger_protect_source() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
            IF EXISTS (SELECT 1 FROM "LedgerVouchers" WHERE "DocumentId" = OLD."Id")
                AND NEW IS DISTINCT FROM OLD THEN
                RAISE EXCEPTION 'ledger_source_immutable' USING ERRCODE = '23514';
            END IF;
            RETURN NEW;
        END $$;
        CREATE TRIGGER ledger_protect_source BEFORE UPDATE ON "AccountingDocuments"
            FOR EACH ROW EXECUTE FUNCTION taxora_ledger_protect_source();

        -- Read projections: scope all queries to an authorized organization AND fiscal year.
        CREATE VIEW "LedgerJournal" AS
            SELECT v."OrganizationId", v."Year", v."Id" AS "VoucherId", v."Number",
                v."PostingDate", v."DocumentDate", v."DocumentId", v."PostedAt",
                l."LineNumber", l."Account", a."Name" AS "AccountName", l."Debit", l."Credit"
            FROM "LedgerVouchers" v JOIN "LedgerVoucherLines" l ON l."VoucherId" = v."Id"
            JOIN "LedgerAccounts" a ON (a."OrganizationId", a."Year", a."Code") =
                (l."OrganizationId", l."Year", l."Account")
            WHERE v."Sealed";
        CREATE VIEW "LedgerGeneralLedger" AS
            SELECT j.*, sum(j."Debit" - j."Credit") OVER (
                PARTITION BY j."OrganizationId", j."Year", j."Account"
                ORDER BY j."PostingDate", j."Number", j."LineNumber"
                ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW) AS "MovementBalance"
            FROM "LedgerJournal" j;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$ BEGIN
            IF EXISTS (SELECT 1 FROM "LedgerVouchers") THEN
                RAISE EXCEPTION 'Refusing to remove a ledger containing accounting records';
            END IF;
        END $$;
        DROP TRIGGER ledger_protect_source ON "AccountingDocuments";
        DROP FUNCTION taxora_ledger_protect_source();
        DROP VIEW "LedgerGeneralLedger";
        DROP VIEW "LedgerJournal";
        DROP TABLE "LedgerVoucherLines";
        DROP TABLE "LedgerVouchers";
        DROP TABLE "LedgerAccounts";
        DROP TABLE "LedgerFiscalYears";
        DROP FUNCTION taxora_ledger_require_balanced();
        DROP FUNCTION taxora_ledger_line_guard();
        DROP FUNCTION taxora_ledger_header_guard();
        DROP FUNCTION taxora_ledger_immutable();
        DROP FUNCTION taxora_ledger_year_guard();
        """);
}
