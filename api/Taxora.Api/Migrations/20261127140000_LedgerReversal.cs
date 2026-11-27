using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261127140000_LedgerReversal")]
public sealed class LedgerReversal : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        ALTER TABLE "LedgerVouchers" ADD COLUMN "ReversesVoucherId" uuid NULL;
        ALTER TABLE "LedgerVouchers" ADD CONSTRAINT "FK_LedgerReversal_Original"
            FOREIGN KEY ("OrganizationId", "Year", "ReversesVoucherId")
            REFERENCES "LedgerVouchers" ("OrganizationId", "Year", "Id") ON DELETE RESTRICT;
        ALTER TABLE "LedgerVouchers" DROP CONSTRAINT "LedgerVouchers_DocumentId_key";
        CREATE UNIQUE INDEX "UX_LedgerOriginal_Document" ON "LedgerVouchers" ("DocumentId")
            WHERE "ReversesVoucherId" IS NULL;
        CREATE UNIQUE INDEX "UX_LedgerReversal_Original" ON "LedgerVouchers" ("ReversesVoucherId")
            WHERE "ReversesVoucherId" IS NOT NULL;

        CREATE FUNCTION taxora_ledger_reversal_guard() RETURNS trigger LANGUAGE plpgsql AS $$
        DECLARE original "LedgerVouchers"%ROWTYPE;
        BEGIN
            IF NEW."ReversesVoucherId" IS NULL THEN RETURN NEW; END IF;
            SELECT * INTO original FROM "LedgerVouchers" WHERE "Id" = NEW."ReversesVoucherId";
            IF NOT FOUND OR NOT original."Sealed" OR original."ReversesVoucherId" IS NOT NULL
                OR original."OrganizationId" <> NEW."OrganizationId" OR original."Year" <> NEW."Year"
                OR original."DocumentId" <> NEW."DocumentId" OR original."DocumentRevision" <> NEW."DocumentRevision"
                OR original."SourceSha256" <> NEW."SourceSha256" OR original."DocumentDate" <> NEW."DocumentDate"
                OR original."PostingDate" > NEW."PostingDate" OR original."Number" >= NEW."Number"
                OR nullif(trim(NEW."Evidence"->>'reason'), '') IS NULL THEN
                RAISE EXCEPTION 'ledger_invalid_reversal' USING ERRCODE = '23514';
            END IF;
            RETURN NEW;
        END $$;
        CREATE TRIGGER ledger_reversal_guard BEFORE INSERT ON "LedgerVouchers"
            FOR EACH ROW EXECUTE FUNCTION taxora_ledger_reversal_guard();

        CREATE FUNCTION taxora_ledger_reversal_lines() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
            IF NEW."ReversesVoucherId" IS NULL THEN RETURN NULL; END IF;
            IF EXISTS (
                (SELECT "LineNumber", "Account", "Debit", "Credit" FROM "LedgerVoucherLines" WHERE "VoucherId" = NEW."Id"
                 EXCEPT
                 SELECT "LineNumber", "Account", "Credit", "Debit" FROM "LedgerVoucherLines" WHERE "VoucherId" = NEW."ReversesVoucherId")
                UNION ALL
                (SELECT "LineNumber", "Account", "Credit", "Debit" FROM "LedgerVoucherLines" WHERE "VoucherId" = NEW."ReversesVoucherId"
                 EXCEPT
                 SELECT "LineNumber", "Account", "Debit", "Credit" FROM "LedgerVoucherLines" WHERE "VoucherId" = NEW."Id")
            ) THEN RAISE EXCEPTION 'ledger_reversal_lines_mismatch' USING ERRCODE = '23514'; END IF;
            RETURN NULL;
        END $$;
        CREATE CONSTRAINT TRIGGER ledger_reversal_lines AFTER INSERT ON "LedgerVouchers"
            DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION taxora_ledger_reversal_lines();
        """);

    protected override void Down(MigrationBuilder m) => m.Sql("""
        DO $$ BEGIN
            IF EXISTS (SELECT 1 FROM "LedgerVouchers" WHERE "ReversesVoucherId" IS NOT NULL) THEN
                RAISE EXCEPTION 'Refusing to remove reversal history';
            END IF;
        END $$;
        DROP TRIGGER ledger_reversal_lines ON "LedgerVouchers";
        DROP FUNCTION taxora_ledger_reversal_lines();
        DROP TRIGGER ledger_reversal_guard ON "LedgerVouchers";
        DROP FUNCTION taxora_ledger_reversal_guard();
        DROP INDEX "UX_LedgerReversal_Original";
        DROP INDEX "UX_LedgerOriginal_Document";
        ALTER TABLE "LedgerVouchers" DROP CONSTRAINT "FK_LedgerReversal_Original";
        ALTER TABLE "LedgerVouchers" DROP COLUMN "ReversesVoucherId";
        ALTER TABLE "LedgerVouchers" ADD UNIQUE ("DocumentId");
        """);
}
