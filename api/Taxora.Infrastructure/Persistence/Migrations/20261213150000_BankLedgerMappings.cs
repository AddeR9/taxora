using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261213150000_BankLedgerMappings")]
public sealed class BankLedgerMappings : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE "BankImportAccounts" ADD CONSTRAINT "AK_BankImportAccounts_TenantId" UNIQUE ("OrganizationId","Id");
        CREATE TABLE "BankLedgerMappings" (
          "Id" uuid NOT NULL,
          "OrganizationId" uuid NOT NULL,
          "BankAccountId" uuid NOT NULL,
          "LedgerAccount" character varying(4) NOT NULL,
          "AssignedBy" uuid NOT NULL,
          "AssignedAt" timestamp with time zone NOT NULL,
          CONSTRAINT "PK_BankLedgerMappings" PRIMARY KEY ("Id"),
          CONSTRAINT "FK_BankLedgerMappings_Bank" FOREIGN KEY ("OrganizationId","BankAccountId")
            REFERENCES "BankImportAccounts" ("OrganizationId","Id") ON DELETE RESTRICT,
          CONSTRAINT "FK_BankLedgerMappings_Actor" FOREIGN KEY ("AssignedBy") REFERENCES "Users" ("Id") ON DELETE RESTRICT,
          CONSTRAINT "CK_BankLedgerMappings_Id" CHECK ("Id" <> '00000000-0000-0000-0000-000000000000'),
          CONSTRAINT "CK_BankLedgerMappings_Account" CHECK ("LedgerAccount" ~ '^193[0-9]$')
        );
        CREATE UNIQUE INDEX "IX_BankLedgerMappings_Bank" ON "BankLedgerMappings" ("OrganizationId","BankAccountId");
        CREATE UNIQUE INDEX "IX_BankLedgerMappings_Ledger" ON "BankLedgerMappings" ("OrganizationId","LedgerAccount");
        CREATE INDEX "IX_BankLedgerMappings_AssignedBy" ON "BankLedgerMappings" ("AssignedBy");

        CREATE FUNCTION taxora_bank_ledger_mapping_admit() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          PERFORM 1 FROM "BankImportAccounts"
            WHERE "OrganizationId"=NEW."OrganizationId" AND "Id"=NEW."BankAccountId" AND "Kind"='business' FOR UPDATE;
          IF NOT FOUND OR NOT EXISTS (SELECT 1 FROM "OrganizationMembers"
              WHERE "OrganizationId"=NEW."OrganizationId" AND "UserId"=NEW."AssignedBy" AND "Role"='owner') THEN
            RAISE EXCEPTION 'Bank ledger mapping requires an owned business account' USING ERRCODE='23514';
          END IF;
          RETURN NEW;
        END $$;
        CREATE TRIGGER "TR_BankLedgerMappings_Admit" BEFORE INSERT ON "BankLedgerMappings"
          FOR EACH ROW EXECUTE FUNCTION taxora_bank_ledger_mapping_admit();
        CREATE FUNCTION taxora_bank_ledger_mapping_immutable() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          RAISE EXCEPTION 'Bank ledger mapping is immutable' USING ERRCODE='23514';
        END $$;
        CREATE TRIGGER "TR_BankLedgerMappings_Immutable" BEFORE UPDATE OR DELETE ON "BankLedgerMappings"
          FOR EACH ROW EXECUTE FUNCTION taxora_bank_ledger_mapping_immutable();
        CREATE TRIGGER "TR_BankLedgerMappings_NoTruncate" BEFORE TRUNCATE ON "BankLedgerMappings"
          FOR EACH STATEMENT EXECUTE FUNCTION taxora_bank_ledger_mapping_immutable();
        """);
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.NotSupportedException("Preserve bank ledger assignment history.");
}
