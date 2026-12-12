using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261212165000_SupplementalBankPaymentEvidence")]
public sealed class SupplementalBankPaymentEvidence : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE "BankDocumentLinks" ADD COLUMN "SupplementalPaymentId" uuid NULL;
        ALTER TABLE "BankDocumentLinks" ADD CONSTRAINT "FK_BankDocumentLinks_Payments_SupplementalPaymentId"
          FOREIGN KEY ("SupplementalPaymentId") REFERENCES "Payments" ("Id") ON DELETE RESTRICT;
        CREATE INDEX "IX_BankDocumentLinks_SupplementalPaymentId" ON "BankDocumentLinks" ("SupplementalPaymentId");

        CREATE OR REPLACE FUNCTION taxora_guard_bank_link_manual_history() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          UPDATE "AccountingDocuments" SET "Revision" = "Revision" WHERE "Id" = NEW."DocumentId";
          -- A released link is not permission to spend the same bank row
          -- on another still-active payment. Reattachment to the same ID is fine.
          UPDATE "BankImportTransactions" SET "RowNumber" = "RowNumber" WHERE "Id" = NEW."TransactionId";
          IF EXISTS (
            SELECT 1 FROM "BankDocumentLinks" prior
            JOIN "PaymentAllocations" a ON a."PaymentId" = prior."SupplementalPaymentId" AND a."ReleasedAt" IS NULL
            WHERE prior."TransactionId" = NEW."TransactionId"
              AND prior."SupplementalPaymentId" IS DISTINCT FROM NEW."SupplementalPaymentId"
          ) THEN
            RAISE EXCEPTION 'Bank evidence is reserved by an active payment'
              USING ERRCODE = '23514', CONSTRAINT = 'CK_BankDocumentLinks_ManualPaymentGuard';
          END IF;
          IF NEW."SupplementalPaymentId" IS NULL THEN
            IF EXISTS (SELECT 1 FROM "ManualPaymentSources" s WHERE s."DocumentId" = NEW."DocumentId") THEN
              RAISE EXCEPTION 'Manual payment history requires source reconciliation'
                USING ERRCODE = '23514', CONSTRAINT = 'CK_BankDocumentLinks_ManualPaymentGuard';
            END IF;
            RETURN NEW;
          END IF;

          IF NEW."ReleasedAt" IS NOT NULL OR NOT EXISTS (
            SELECT 1 FROM "AccountingDocuments" d
            JOIN "ManualPaymentSources" s ON s."OrganizationId" = d."OrganizationId"
              AND s."DocumentId" = d."Id" AND s."DocumentRevision" = d."Revision"
            JOIN "Payments" p ON p."OrganizationId" = s."OrganizationId" AND p."Id" = s."PaymentId"
            JOIN "PaymentAllocations" a ON a."OrganizationId" = s."OrganizationId"
              AND a."PaymentId" = s."PaymentId" AND a."DocumentId" = d."Id"
              AND a."DocumentRevision" = d."Revision" AND a."ReleasedAt" IS NULL
            JOIN "BankImportTransactions" t ON t."Id" = NEW."TransactionId"
            JOIN "BankImportBatches" b ON b."Id" = t."BatchId"
            JOIN "BankImportAccounts" ba ON ba."Id" = b."AccountId" AND ba."OrganizationId" = d."OrganizationId"
            JOIN "BankTransactionReviews" r ON r."TransactionId" = t."Id" AND r."Version" = NEW."ReviewVersion"
            WHERE d."Id" = NEW."DocumentId" AND d."Revision" = NEW."DocumentRevision"
              AND d."ExcludedAt" IS NULL AND d."Currency" = 'SEK' AND d."Status" = 'needs_review'
              AND d."PostingJson" IS NULL AND d."ReviewedAt" IS NULL
              AND p."Id" = NEW."SupplementalPaymentId" AND p."Direction" = 0 AND a."Direction" = 0
              AND p."EvidenceId" = p."Id" AND p."PaymentDate" = t."BookingDate"
              AND t."Amount" < 0 AND p."Amount" = -t."Amount" AND a."Amount" = p."Amount"
              AND d."GrossAmount" = p."Amount" AND r."Decision" = 'business' AND r."BusinessAmount" = p."Amount"
              AND NOT EXISTS (SELECT 1 FROM "BankTransactionReviews" newer
                WHERE newer."TransactionId" = t."Id" AND newer."Version" > r."Version")
              AND NOT EXISTS (SELECT 1 FROM "BankSettlementSources" bs WHERE bs."TransactionId" = t."Id")
              AND NOT EXISTS (SELECT 1 FROM "AccountingEvents" e
                WHERE e."OrganizationId" = d."OrganizationId" AND e."DocumentId" = d."Id")
          ) THEN
            RAISE EXCEPTION 'Supplemental evidence does not match an active payment'
              USING ERRCODE = '23514', CONSTRAINT = 'CK_BankDocumentLinks_ManualPaymentGuard';
          END IF;
          RETURN NEW;
        END;
        $$;

        -- A review cannot silently invalidate active supplemental evidence.
        -- Release the bank link first; the confirmed payment remains intact.
        CREATE FUNCTION taxora_guard_supplemental_bank_review() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          UPDATE "BankImportTransactions" SET "RowNumber" = "RowNumber" WHERE "Id" = NEW."TransactionId";
          IF EXISTS (SELECT 1 FROM "BankDocumentLinks" l WHERE l."TransactionId" = NEW."TransactionId"
              AND l."SupplementalPaymentId" IS NOT NULL AND l."ReleasedAt" IS NULL) THEN
            RAISE EXCEPTION 'Release supplemental bank evidence before changing its review'
              USING ERRCODE = '23514', CONSTRAINT = 'CK_BankReview_SupplementalPaymentGuard';
          END IF;
          RETURN NEW;
        END;
        $$;
        CREATE TRIGGER "TR_BankReview_SupplementalPaymentGuard" BEFORE INSERT ON "BankTransactionReviews"
          FOR EACH ROW EXECUTE FUNCTION taxora_guard_supplemental_bank_review();
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.NotSupportedException("Preserve supplemental bank payment evidence.");
}
