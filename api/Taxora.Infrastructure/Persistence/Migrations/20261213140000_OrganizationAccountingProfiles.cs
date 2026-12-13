using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261213140000_OrganizationAccountingProfiles")]
public sealed class OrganizationAccountingProfiles : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE "OrganizationAccountingProfiles" (
          "Id" uuid NOT NULL,
          "OrganizationId" uuid NOT NULL,
          "FiscalYearId" uuid NOT NULL,
          "Version" integer NOT NULL,
          "Method" integer NOT NULL,
          "VatRegistration" integer NOT NULL,
          "VatPeriod" integer NOT NULL,
          "AttestedBy" uuid NOT NULL,
          "AttestedAt" timestamp with time zone NOT NULL,
          CONSTRAINT "PK_OrganizationAccountingProfiles" PRIMARY KEY ("Id"),
          CONSTRAINT "FK_AccountingProfiles_Year" FOREIGN KEY ("OrganizationId","FiscalYearId")
            REFERENCES "FiscalYears" ("OrganizationId","Id") ON DELETE RESTRICT,
          CONSTRAINT "FK_AccountingProfiles_Actor" FOREIGN KEY ("AttestedBy") REFERENCES "Users" ("Id") ON DELETE RESTRICT,
          CONSTRAINT "CK_AccountingProfiles_Identity" CHECK ("Id" <> '00000000-0000-0000-0000-000000000000'),
          CONSTRAINT "CK_AccountingProfiles_Version" CHECK ("Version" > 0),
          CONSTRAINT "CK_AccountingProfiles_Method" CHECK ("Method" IN (0,1,2)),
          CONSTRAINT "CK_AccountingProfiles_Vat" CHECK ("VatRegistration" IN (0,1,2) AND "VatPeriod" IN (0,1,2,3) AND ("VatRegistration" = 1 OR "VatPeriod" = 0))
        );
        CREATE UNIQUE INDEX "IX_OrganizationAccountingProfiles_OrganizationId_FiscalYearId_Version"
          ON "OrganizationAccountingProfiles" ("OrganizationId","FiscalYearId","Version");
        CREATE INDEX "IX_OrganizationAccountingProfiles_AttestedBy" ON "OrganizationAccountingProfiles" ("AttestedBy");

        CREATE FUNCTION taxora_accounting_profile_admit() RETURNS trigger LANGUAGE plpgsql AS $$
        DECLARE prior_version integer; prior_at timestamptz;
        BEGIN
          UPDATE "FiscalYears" SET "Year" = "Year"
          WHERE "OrganizationId" = NEW."OrganizationId" AND "Id" = NEW."FiscalYearId";
          IF NOT FOUND THEN RAISE EXCEPTION 'Unknown profile fiscal year' USING ERRCODE = '23514'; END IF;
          IF NOT EXISTS (SELECT 1 FROM "OrganizationMembers" WHERE "OrganizationId" = NEW."OrganizationId"
              AND "UserId" = NEW."AttestedBy" AND "Role" = 'owner') THEN
            RAISE EXCEPTION 'Profile requires owner' USING ERRCODE = '23514';
          END IF;
          IF EXISTS (SELECT 1 FROM "FiscalPeriods" WHERE "OrganizationId" = NEW."OrganizationId"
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
        CREATE TRIGGER "TR_AccountingProfiles_Admit" BEFORE INSERT ON "OrganizationAccountingProfiles"
          FOR EACH ROW EXECUTE FUNCTION taxora_accounting_profile_admit();

        CREATE FUNCTION taxora_accounting_profile_immutable() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          RAISE EXCEPTION 'Accounting profile history is immutable' USING ERRCODE = '23514';
        END $$;
        CREATE TRIGGER "TR_AccountingProfiles_Immutable" BEFORE UPDATE OR DELETE ON "OrganizationAccountingProfiles"
          FOR EACH ROW EXECUTE FUNCTION taxora_accounting_profile_immutable();
        CREATE TRIGGER "TR_AccountingProfiles_NoTruncate" BEFORE TRUNCATE ON "OrganizationAccountingProfiles"
          FOR EACH STATEMENT EXECUTE FUNCTION taxora_accounting_profile_immutable();
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.NotSupportedException("Preserve accounting profile history.");
}
