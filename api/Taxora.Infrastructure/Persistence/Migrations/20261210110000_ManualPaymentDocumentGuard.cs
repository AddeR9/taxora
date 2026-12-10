using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261210110000_ManualPaymentDocumentGuard")]
public sealed class ManualPaymentDocumentGuard : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION taxora_guard_manual_payment_document() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          IF TG_OP = 'DELETE' THEN
            IF EXISTS (SELECT 1 FROM "ManualPaymentSources" s
              WHERE s."OrganizationId" = OLD."OrganizationId" AND s."DocumentId" = OLD."Id") THEN
              RAISE EXCEPTION 'Document has manual payment history'
                USING ERRCODE = '23514', CONSTRAINT = 'CK_AccountingDocuments_ManualPaymentGuard';
            END IF;
            RETURN OLD;
          END IF;
          IF NEW IS DISTINCT FROM OLD AND EXISTS (
            SELECT 1 FROM "ManualPaymentSources" s
            JOIN "PaymentAllocations" a ON a."OrganizationId" = s."OrganizationId"
              AND a."PaymentId" = s."PaymentId" AND a."DocumentId" = s."DocumentId"
            WHERE s."OrganizationId" = OLD."OrganizationId" AND s."DocumentId" = OLD."Id"
              AND a."ReleasedAt" IS NULL
          ) THEN
            RAISE EXCEPTION 'Release manual payment before modifying its document'
              USING ERRCODE = '23514', CONSTRAINT = 'CK_AccountingDocuments_ManualPaymentGuard';
          END IF;
          RETURN NEW;
        END;
        $$;
        CREATE TRIGGER "TR_AccountingDocuments_ManualPaymentGuard"
          BEFORE UPDATE OR DELETE ON "AccountingDocuments"
          FOR EACH ROW EXECUTE FUNCTION taxora_guard_manual_payment_document();

        CREATE FUNCTION taxora_guard_bank_link_manual_history() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          -- A real row version change serializes a competing manual registration
          -- with the bank link insert, even when the logical revision stays unchanged.
          UPDATE "AccountingDocuments" SET "Revision" = "Revision" WHERE "Id" = NEW."DocumentId";
          IF EXISTS (SELECT 1 FROM "ManualPaymentSources" s WHERE s."DocumentId" = NEW."DocumentId") THEN
            RAISE EXCEPTION 'Manual payment history requires source reconciliation'
              USING ERRCODE = '23514', CONSTRAINT = 'CK_BankDocumentLinks_ManualPaymentGuard';
          END IF;
          RETURN NEW;
        END;
        $$;
        CREATE TRIGGER "TR_BankDocumentLinks_ManualPaymentGuard"
          BEFORE INSERT ON "BankDocumentLinks"
          FOR EACH ROW EXECUTE FUNCTION taxora_guard_bank_link_manual_history();
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.NotSupportedException("Preserve payment source integrity.");
}
