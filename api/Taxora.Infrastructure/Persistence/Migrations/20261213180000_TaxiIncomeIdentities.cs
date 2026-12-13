using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261213180000_TaxiIncomeIdentities")]
public sealed class TaxiIncomeIdentities : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE "TaxiIncomeIdentities" (
          "Id" uuid NOT NULL,
          "OrganizationId" uuid NOT NULL,
          "Provider" integer NOT NULL,
          "ProviderAccountKey" character varying(200) COLLATE "C" NOT NULL,
          "Kind" integer NOT NULL,
          "ExternalEventKey" character varying(200) COLLATE "C" NOT NULL,
          "ReportId" uuid NOT NULL,
          "SourceRevision" uuid NOT NULL,
          "EvidenceId" uuid NOT NULL,
          "ReservedBy" uuid NOT NULL,
          "ReservedAt" timestamp with time zone NOT NULL,
          CONSTRAINT "PK_TaxiIncomeIdentities" PRIMARY KEY ("Id"),
          CONSTRAINT "FK_TaxiIncomeIdentities_Organization" FOREIGN KEY ("OrganizationId") REFERENCES "Organizations" ("Id") ON DELETE RESTRICT,
          CONSTRAINT "FK_TaxiIncomeIdentities_Actor" FOREIGN KEY ("ReservedBy") REFERENCES "Users" ("Id") ON DELETE RESTRICT,
          CONSTRAINT "CK_TaxiIncomeIdentities_Identity" CHECK ("Id" <> '00000000-0000-0000-0000-000000000000' AND "ReportId" <> '00000000-0000-0000-0000-000000000000' AND "SourceRevision" <> '00000000-0000-0000-0000-000000000000' AND "EvidenceId" <> '00000000-0000-0000-0000-000000000000'),
          CONSTRAINT "CK_TaxiIncomeIdentities_Keys" CHECK ("ProviderAccountKey" COLLATE "C" ~ '^[!-~]{1,200}$' AND "ExternalEventKey" COLLATE "C" ~ '^[!-~]{1,200}$'),
          CONSTRAINT "CK_TaxiIncomeIdentities_Provider" CHECK ("Provider" IN (0,1,2)),
          CONSTRAINT "CK_TaxiIncomeIdentities_Kind" CHECK ("Kind" IN (0,1,2,3))
        );
        CREATE UNIQUE INDEX "IX_TaxiIncomeIdentities_ProviderEvent" ON "TaxiIncomeIdentities"
          ("OrganizationId","Provider","ProviderAccountKey","Kind","ExternalEventKey");
        CREATE INDEX "IX_TaxiIncomeIdentities_ReservedBy" ON "TaxiIncomeIdentities" ("ReservedBy");

        CREATE FUNCTION taxora_taxi_income_identity_admit() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          IF NOT EXISTS (SELECT 1 FROM "OrganizationMembers" m WHERE m."OrganizationId"=NEW."OrganizationId"
              AND m."UserId"=NEW."ReservedBy" AND m."Role"='owner') THEN
            RAISE EXCEPTION 'Taxi event identity requires owner scope' USING ERRCODE='23514';
          END IF;
          IF NEW."Provider"=0 THEN
            PERFORM 1 FROM "MonthlyReports" r WHERE r."OrganizationId"=NEW."OrganizationId"
              AND r."Id"=NEW."ReportId" AND r."Source"='akarnet' FOR UPDATE;
            IF NOT FOUND OR NEW."SourceRevision" IS DISTINCT FROM (
              SELECT d."Id" FROM "SourceDocuments" d WHERE d."OrganizationId"=NEW."OrganizationId"
                AND d."MonthlyReportId"=NEW."ReportId" AND d."ValidationStatus" IN ('pending_review','verified_empty')
              ORDER BY d."CreatedAt" DESC,d."Id" DESC LIMIT 1) THEN
              RAISE EXCEPTION 'Taxi identity source is stale or outside scope' USING ERRCODE='23514';
            END IF;
          ELSE
            PERFORM 1 FROM "AccountingDocuments" d WHERE d."OrganizationId"=NEW."OrganizationId"
              AND d."Id"=NEW."ReportId" AND d."Revision"=NEW."SourceRevision"
              AND d."ExcludedAt" IS NULL AND d."Status"<>'excluded'
              AND d."AnalysisState"='income_review' AND d."IncomeStatementJson" IS NOT NULL
              AND d."Supplier"=CASE NEW."Provider" WHEN 1 THEN 'Uber' WHEN 2 THEN 'Bolt' END
              FOR UPDATE;
            IF NOT FOUND THEN
              RAISE EXCEPTION 'Taxi identity source is stale or outside scope' USING ERRCODE='23514';
            END IF;
          END IF;
          RETURN NEW;
        END $$;
        CREATE TRIGGER "TR_TaxiIncomeIdentities_Admit" BEFORE INSERT ON "TaxiIncomeIdentities"
          FOR EACH ROW EXECUTE FUNCTION taxora_taxi_income_identity_admit();
        CREATE FUNCTION taxora_taxi_income_identity_immutable() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          RAISE EXCEPTION 'Taxi income event identities are immutable' USING ERRCODE='23514';
        END $$;
        CREATE TRIGGER "TR_TaxiIncomeIdentities_Immutable" BEFORE UPDATE OR DELETE ON "TaxiIncomeIdentities"
          FOR EACH ROW EXECUTE FUNCTION taxora_taxi_income_identity_immutable();
        CREATE TRIGGER "TR_TaxiIncomeIdentities_NoTruncate" BEFORE TRUNCATE ON "TaxiIncomeIdentities"
          FOR EACH STATEMENT EXECUTE FUNCTION taxora_taxi_income_identity_immutable();
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.NotSupportedException("Preserve provider event identity history.");
}
