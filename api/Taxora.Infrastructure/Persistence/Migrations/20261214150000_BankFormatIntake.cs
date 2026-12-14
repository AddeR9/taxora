using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261214150000_BankFormatIntake")]
public sealed class BankFormatIntake : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        CREATE TABLE "BankImportFormatVersions" (
          "Signature" varchar(64) COLLATE "C" NOT NULL CHECK ("Signature" ~ '^[0-9A-F]{64}$'),
          "Version" integer NOT NULL CHECK ("Version">0),
          "MappingJson" varchar(1000) NOT NULL,
          "Enabled" boolean NOT NULL,
          "ActorId" uuid NOT NULL REFERENCES "Users"("Id") ON DELETE RESTRICT,
          "CreatedAt" timestamptz NOT NULL,
          PRIMARY KEY ("Signature","Version")
        );
        CREATE TABLE "BankIntakeCases" (
          "Id" uuid PRIMARY KEY,
          "OrganizationId" uuid NOT NULL REFERENCES "Organizations"("Id") ON DELETE RESTRICT,
          "UploadedBy" uuid NOT NULL REFERENCES "Users"("Id") ON DELETE RESTRICT,
          "FileName" varchar(300) NOT NULL,
          "Extension" varchar(5) NOT NULL CHECK ("Extension" IN ('.csv','.xls','.xlsx')),
          "Sha256" varchar(64) COLLATE "C" NOT NULL CHECK ("Sha256" ~ '^[0-9A-F]{64}$'),
          "Original" bytea NOT NULL CHECK (octet_length("Original") BETWEEN 1 AND 2000000),
          "Revision" uuid NOT NULL,
          "CreatedAt" timestamptz NOT NULL,
          "BatchId" uuid REFERENCES "BankImportBatches"("Id") ON DELETE RESTRICT,
          "ResolvedAt" timestamptz,
          "WithdrawnAt" timestamptz,
          "WithdrawnBy" uuid REFERENCES "Users"("Id") ON DELETE RESTRICT,
          "ResolvedBy" uuid REFERENCES "Users"("Id") ON DELETE RESTRICT,
          "FormatSignature" varchar(64) COLLATE "C",
          "FormatVersion" integer,
          "ResolutionReason" varchar(500),
          CHECK (("WithdrawnAt" IS NULL AND "WithdrawnBy" IS NULL) OR ("WithdrawnAt" IS NOT NULL AND "WithdrawnBy" IS NOT NULL AND "ResolvedAt" IS NULL)),
          FOREIGN KEY ("FormatSignature","FormatVersion") REFERENCES "BankImportFormatVersions"("Signature","Version") ON DELETE RESTRICT,
          CHECK (("BatchId" IS NULL AND "ResolvedAt" IS NULL AND "ResolvedBy" IS NULL AND "FormatSignature" IS NULL AND "FormatVersion" IS NULL AND "ResolutionReason" IS NULL)
            OR ("BatchId" IS NOT NULL AND "ResolvedAt" IS NOT NULL AND "ResolvedBy" IS NOT NULL AND "FormatSignature" IS NOT NULL AND "FormatVersion" IS NOT NULL AND "ResolutionReason" IS NOT NULL))
        );
        CREATE UNIQUE INDEX "UX_BankIntakeCases_ActiveHash" ON "BankIntakeCases" ("OrganizationId","Sha256") WHERE "WithdrawnAt" IS NULL;
        CREATE TABLE "BankIntakeAccountBindings" (
          "OrganizationId" uuid NOT NULL REFERENCES "Organizations"("Id") ON DELETE RESTRICT,
          "Signature" varchar(64) COLLATE "C" NOT NULL,
          "Version" integer NOT NULL,
          "IdentityKey" varchar(64) COLLATE "C" NOT NULL CHECK ("IdentityKey" ~ '^[0-9A-F]{64}$'),
          "AccountId" uuid NOT NULL REFERENCES "BankImportAccounts"("Id") ON DELETE RESTRICT,
          "ActorId" uuid NOT NULL REFERENCES "Users"("Id") ON DELETE RESTRICT,
          "CreatedAt" timestamptz NOT NULL,
          PRIMARY KEY ("OrganizationId","Signature","Version","IdentityKey"),
          FOREIGN KEY ("Signature","Version") REFERENCES "BankImportFormatVersions"("Signature","Version") ON DELETE RESTRICT
        );
        CREATE FUNCTION taxora_bank_intake_binding_scope() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          IF NOT EXISTS (SELECT 1 FROM "BankImportAccounts" a WHERE a."Id"=NEW."AccountId" AND a."OrganizationId"=NEW."OrganizationId") THEN
            RAISE EXCEPTION 'Intake account scope mismatch' USING ERRCODE='23514';
          END IF;
          RETURN NEW;
        END; $$;
        CREATE TRIGGER "TR_BankIntakeAccountBindings_Scope" BEFORE INSERT ON "BankIntakeAccountBindings"
          FOR EACH ROW EXECUTE FUNCTION taxora_bank_intake_binding_scope();
        CREATE TABLE "ReviewCompletionPush" (
          "NoticeId" uuid PRIMARY KEY REFERENCES "ReportNotices"("Id") ON DELETE CASCADE,
          "OrganizationId" uuid NOT NULL REFERENCES "Organizations"("Id") ON DELETE RESTRICT,
          "UserId" uuid NOT NULL REFERENCES "Users"("Id") ON DELETE RESTRICT,
          "CreatedAt" timestamptz NOT NULL,
          "HandledAt" timestamptz
        );
        CREATE INDEX "IX_ReviewCompletionPush_Queue" ON "ReviewCompletionPush" ("CreatedAt") WHERE "HandledAt" IS NULL;
        CREATE INDEX "IX_BankIntakeCases_Queue" ON "BankIntakeCases" ("CreatedAt","Id") WHERE "ResolvedAt" IS NULL AND "WithdrawnAt" IS NULL;
        CREATE FUNCTION taxora_bank_format_immutable() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN RAISE EXCEPTION 'Format history is immutable' USING ERRCODE='23514'; END; $$;
        CREATE TRIGGER "TR_BankImportFormatVersions_Immutable" BEFORE UPDATE OR DELETE ON "BankImportFormatVersions"
          FOR EACH ROW EXECUTE FUNCTION taxora_bank_format_immutable();
        CREATE TRIGGER "TR_BankImportFormatVersions_NoTruncate" BEFORE TRUNCATE ON "BankImportFormatVersions"
          FOR EACH STATEMENT EXECUTE FUNCTION taxora_bank_format_immutable();
        CREATE TRIGGER "TR_BankIntakeAccountBindings_Immutable" BEFORE UPDATE OR DELETE ON "BankIntakeAccountBindings"
          FOR EACH ROW EXECUTE FUNCTION taxora_bank_format_immutable();
        CREATE TRIGGER "TR_BankIntakeAccountBindings_NoTruncate" BEFORE TRUNCATE ON "BankIntakeAccountBindings"
          FOR EACH STATEMENT EXECUTE FUNCTION taxora_bank_format_immutable();
        CREATE FUNCTION taxora_bank_intake_guard() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          IF TG_OP='DELETE' OR TG_OP='TRUNCATE' THEN RAISE EXCEPTION 'Intake history is immutable' USING ERRCODE='23514'; END IF;
          IF OLD."ResolvedAt" IS NOT NULL OR OLD."WithdrawnAt" IS NOT NULL OR NEW."Id"<>OLD."Id" OR NEW."OrganizationId"<>OLD."OrganizationId"
            OR NEW."UploadedBy"<>OLD."UploadedBy" OR NEW."Sha256"<>OLD."Sha256" OR NEW."Original"<>OLD."Original"
            OR NEW."FileName"<>OLD."FileName" OR NEW."Extension"<>OLD."Extension" OR NEW."CreatedAt"<>OLD."CreatedAt"
            OR (NEW."ResolvedAt" IS NULL AND NEW."WithdrawnAt" IS NULL) OR NEW."Revision"=OLD."Revision" THEN
            RAISE EXCEPTION 'Invalid intake resolution' USING ERRCODE='23514';
          END IF;
          IF NEW."WithdrawnAt" IS NOT NULL THEN RETURN NEW; END IF;
          IF NOT EXISTS (SELECT 1 FROM "BankImportBatches" b JOIN "BankImportAccounts" a ON a."Id"=b."AccountId"
            WHERE b."Id"=NEW."BatchId" AND a."OrganizationId"=NEW."OrganizationId") THEN
            RAISE EXCEPTION 'Intake batch scope mismatch' USING ERRCODE='23514';
          END IF;
          RETURN NEW;
        END; $$;
        CREATE TRIGGER "TR_BankIntakeCases_Guard" BEFORE UPDATE OR DELETE ON "BankIntakeCases"
          FOR EACH ROW EXECUTE FUNCTION taxora_bank_intake_guard();
        CREATE TRIGGER "TR_BankIntakeCases_NoTruncate" BEFORE TRUNCATE ON "BankIntakeCases"
          FOR EACH STATEMENT EXECUTE FUNCTION taxora_bank_intake_guard();
        """);
    protected override void Down(MigrationBuilder migrationBuilder)=>throw new NotSupportedException("Preserve intake and approved format history.");
}
