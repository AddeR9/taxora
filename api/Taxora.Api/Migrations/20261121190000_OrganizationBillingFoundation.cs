using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

// Additive V5 migration. Backfill only accounts that have acted as taxi customers.
// The existing user-linked tables and accounting-agency data remain intact.
// Do NOT treat a Taxora user's email as verified evidence of company ownership.
[DbContext(typeof(TaxoraDb))]
[Migration("20261121190000_OrganizationBillingFoundation")]
public sealed class OrganizationBillingFoundation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            CREATE TABLE "Organizations" (
                "Id" uuid NOT NULL PRIMARY KEY,
                "DisplayName" character varying(160) NOT NULL,
                "OrganizationNumber" character varying(24),
                "LegalForm" character varying(32),
                "ProfileStatus" character varying(32) NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL
            );
            CREATE INDEX "IX_Organizations_OrganizationNumber"
                ON "Organizations" ("OrganizationNumber");

            CREATE TABLE "OrganizationMembers" (
                "Id" uuid NOT NULL PRIMARY KEY,
                "OrganizationId" uuid NOT NULL REFERENCES "Organizations" ("Id") ON DELETE CASCADE,
                "UserId" uuid NOT NULL REFERENCES "Users" ("Id") ON DELETE CASCADE,
                "Role" character varying(24) NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL
            );
            CREATE UNIQUE INDEX "IX_OrganizationMembers_OrganizationId_UserId"
                ON "OrganizationMembers" ("OrganizationId", "UserId");
            CREATE INDEX "IX_OrganizationMembers_UserId"
                ON "OrganizationMembers" ("UserId");

            CREATE TABLE "ProviderConnections" (
                "Id" uuid NOT NULL PRIMARY KEY,
                "OrganizationId" uuid NOT NULL REFERENCES "Organizations" ("Id") ON DELETE RESTRICT,
                "Provider" character varying(32) NOT NULL,
                "Status" character varying(32) NOT NULL,
                "IdentityType" character varying(64),
                "ExternalIdentityFingerprint" character varying(64),
                "SessionSecretReference" character varying(300),
                "LastAuthenticatedAt" timestamp with time zone,
                "LastSyncedAt" timestamp with time zone,
                "CreatedAt" timestamp with time zone NOT NULL,
                CONSTRAINT "CK_ProviderConnections_FingerprintFormat"
                    CHECK ("ExternalIdentityFingerprint" IS NULL
                        OR "ExternalIdentityFingerprint" ~ '^[0-9a-f]{64}
            CREATE UNIQUE INDEX "IX_ProviderConnections_OrganizationId_Provider"
                ON "ProviderConnections" ("OrganizationId", "Provider");
            CREATE UNIQUE INDEX "IX_ProviderConnections_Provider_ExternalIdentityFingerprint"
                ON "ProviderConnections" ("Provider", "ExternalIdentityFingerprint")
                WHERE "ExternalIdentityFingerprint" IS NOT NULL;

            CREATE TABLE "OrganizationSubscriptions" (
                "Id" uuid NOT NULL PRIMARY KEY,
                "OrganizationId" uuid NOT NULL REFERENCES "Organizations" ("Id") ON DELETE RESTRICT,
                "PlanCode" character varying(64) NOT NULL,
                "Status" character varying(32) NOT NULL,
                "BillingInterval" character varying(16) NOT NULL,
                "BillingProvider" character varying(32),
                "ProviderCustomerReference" character varying(200),
                "ProviderSubscriptionReference" character varying(200),
                "CurrentPeriodEnd" timestamp with time zone,
                "CreatedAt" timestamp with time zone NOT NULL,
                "UpdatedAt" timestamp with time zone NOT NULL,
                CONSTRAINT "CK_OrganizationSubscriptions_BillingInterval"
                    CHECK ("BillingInterval" IN ('none', 'monthly', 'quarterly')),
                CONSTRAINT "CK_OrganizationSubscriptions_FreeMeansNoPayment"
                    CHECK ("PlanCode" <> 'launch_free'
                        OR ("BillingInterval" = 'none'
                            AND "BillingProvider" IS NULL
                            AND "ProviderCustomerReference" IS NULL
                            AND "ProviderSubscriptionReference" IS NULL))
            );
            CREATE UNIQUE INDEX "IX_OrganizationSubscriptions_OrganizationId"
                ON "OrganizationSubscriptions" ("OrganizationId");

            CREATE TABLE "SubscriptionChanges" (
                "Id" uuid NOT NULL PRIMARY KEY,
                "SubscriptionId" uuid NOT NULL REFERENCES "OrganizationSubscriptions" ("Id") ON DELETE RESTRICT,
                "PreviousPlanCode" character varying(64),
                "NewPlanCode" character varying(64) NOT NULL,
                "Reason" character varying(64) NOT NULL,
                "ChangedByUserId" uuid REFERENCES "Users" ("Id") ON DELETE SET NULL,
                "ChangedAt" timestamp with time zone NOT NULL
            );
            CREATE INDEX "IX_SubscriptionChanges_SubscriptionId_ChangedAt"
                ON "SubscriptionChanges" ("SubscriptionId", "ChangedAt");
            CREATE INDEX "IX_SubscriptionChanges_ChangedByUserId"
                ON "SubscriptionChanges" ("ChangedByUserId");

            -- Nullable bridge columns keep the v4 API working unchanged.
            ALTER TABLE "AkarnetConnections" ADD COLUMN "OrganizationId" uuid;
            ALTER TABLE "MonthlyReports" ADD COLUMN "OrganizationId" uuid;
            ALTER TABLE "AgencyClientLinks" ADD COLUMN "OrganizationId" uuid;

            -- Legacy ownership is one-user/one-taxi-customer. Backfill a distinct
            -- taxi organisation ONLY where there is evidence of a taxi account.
            -- Accounting-agency-only users remain without an organisation.
            INSERT INTO "Organizations" (
                "Id", "DisplayName", "OrganizationNumber", "LegalForm", "ProfileStatus", "CreatedAt"
            )
            SELECT u."Id", 'Åkeri – komplettera företagsuppgifter', NULL, NULL,
                   'needs_details', u."CreatedAt"
            FROM "Users" u
            WHERE EXISTS (SELECT 1 FROM "AkarnetConnections" a WHERE a."UserId" = u."Id")
               OR EXISTS (SELECT 1 FROM "MonthlyReports" r WHERE r."UserId" = u."Id")
               OR EXISTS (SELECT 1 FROM "AgencyClientLinks" l WHERE l."CustomerUserId" = u."Id");

            INSERT INTO "OrganizationMembers" (
                "Id", "OrganizationId", "UserId", "Role", "CreatedAt"
            )
            SELECT u."Id", o."Id", u."Id", 'owner', u."CreatedAt"
            FROM "Organizations" o JOIN "Users" u ON u."Id" = o."Id";

            INSERT INTO "OrganizationSubscriptions" (
                "Id", "OrganizationId", "PlanCode", "Status", "BillingInterval",
                "BillingProvider", "ProviderCustomerReference", "ProviderSubscriptionReference",
                "CurrentPeriodEnd", "CreatedAt", "UpdatedAt"
            )
            SELECT o."Id", o."Id", 'launch_free', 'active', 'none',
                   NULL, NULL, NULL, NULL, o."CreatedAt", o."CreatedAt"
            FROM "Organizations" o;

            INSERT INTO "SubscriptionChanges" (
                "Id", "SubscriptionId", "PreviousPlanCode", "NewPlanCode",
                "Reason", "ChangedByUserId", "ChangedAt"
            )
            SELECT o."Id", o."Id", NULL, 'launch_free', 'launch_grant', NULL,
                   o."CreatedAt"
            FROM "Organizations" o;

            UPDATE "AkarnetConnections" SET "OrganizationId" = "UserId"
            WHERE "OrganizationId" IS NULL;
            UPDATE "MonthlyReports" SET "OrganizationId" = "UserId"
            WHERE "OrganizationId" IS NULL;
            UPDATE "AgencyClientLinks" SET "OrganizationId" = "CustomerUserId"
            WHERE "OrganizationId" IS NULL;

            CREATE UNIQUE INDEX "IX_AkarnetConnections_OrganizationId"
                ON "AkarnetConnections" ("OrganizationId")
                WHERE "OrganizationId" IS NOT NULL;
            CREATE UNIQUE INDEX "IX_MonthlyReports_OrganizationId_Period_Source"
                ON "MonthlyReports" ("OrganizationId", "Period", "Source")
                WHERE "OrganizationId" IS NOT NULL;
            CREATE UNIQUE INDEX "IX_AgencyClientLinks_OrganizationId"
                ON "AgencyClientLinks" ("OrganizationId")
                WHERE "OrganizationId" IS NOT NULL
                AND "Status" IN ('pending_agency', 'pending_email', 'active');

            ALTER TABLE "AkarnetConnections"
                ADD CONSTRAINT "FK_AkarnetConnections_Organizations_OrganizationId"
                FOREIGN KEY ("OrganizationId") REFERENCES "Organizations" ("Id") ON DELETE RESTRICT;
            ALTER TABLE "MonthlyReports"
                ADD CONSTRAINT "FK_MonthlyReports_Organizations_OrganizationId"
                FOREIGN KEY ("OrganizationId") REFERENCES "Organizations" ("Id") ON DELETE RESTRICT;
            ALTER TABLE "AgencyClientLinks"
                ADD CONSTRAINT "FK_AgencyClientLinks_Organizations_OrganizationId"
                FOREIGN KEY ("OrganizationId") REFERENCES "Organizations" ("Id") ON DELETE RESTRICT;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Once financial data has been attached to organisations, an automatic
        // downgrade would lose ownership and audit information.
        throw new NotSupportedException(
            "V5 foundation is additive and must not be rolled back automatically.");
    }
}
),
                CONSTRAINT "CK_ProviderConnections_VerifiedIdentityRequired"
                    CHECK ("Status" <> 'connected'
                        OR ("IdentityType" IS NOT NULL
                            AND "ExternalIdentityFingerprint" IS NOT NULL))
            );
            CREATE UNIQUE INDEX "IX_ProviderConnections_OrganizationId_Provider"
                ON "ProviderConnections" ("OrganizationId", "Provider");
            CREATE UNIQUE INDEX "IX_ProviderConnections_Provider_ExternalIdentityFingerprint"
                ON "ProviderConnections" ("Provider", "ExternalIdentityFingerprint")
                WHERE "ExternalIdentityFingerprint" IS NOT NULL;

            CREATE TABLE "OrganizationSubscriptions" (
                "Id" uuid NOT NULL PRIMARY KEY,
                "OrganizationId" uuid NOT NULL REFERENCES "Organizations" ("Id") ON DELETE RESTRICT,
                "PlanCode" character varying(64) NOT NULL,
                "Status" character varying(32) NOT NULL,
                "BillingInterval" character varying(16) NOT NULL,
                "BillingProvider" character varying(32),
                "ProviderCustomerReference" character varying(200),
                "ProviderSubscriptionReference" character varying(200),
                "CurrentPeriodEnd" timestamp with time zone,
                "CreatedAt" timestamp with time zone NOT NULL,
                "UpdatedAt" timestamp with time zone NOT NULL,
                CONSTRAINT "CK_OrganizationSubscriptions_BillingInterval"
                    CHECK ("BillingInterval" IN ('none', 'monthly', 'quarterly')),
                CONSTRAINT "CK_OrganizationSubscriptions_FreeMeansNoPayment"
                    CHECK ("PlanCode" <> 'launch_free'
                        OR ("BillingInterval" = 'none'
                            AND "BillingProvider" IS NULL
                            AND "ProviderCustomerReference" IS NULL
                            AND "ProviderSubscriptionReference" IS NULL))
            );
            CREATE UNIQUE INDEX "IX_OrganizationSubscriptions_OrganizationId"
                ON "OrganizationSubscriptions" ("OrganizationId");

            CREATE TABLE "SubscriptionChanges" (
                "Id" uuid NOT NULL PRIMARY KEY,
                "SubscriptionId" uuid NOT NULL REFERENCES "OrganizationSubscriptions" ("Id") ON DELETE RESTRICT,
                "PreviousPlanCode" character varying(64),
                "NewPlanCode" character varying(64) NOT NULL,
                "Reason" character varying(64) NOT NULL,
                "ChangedByUserId" uuid REFERENCES "Users" ("Id") ON DELETE SET NULL,
                "ChangedAt" timestamp with time zone NOT NULL
            );
            CREATE INDEX "IX_SubscriptionChanges_SubscriptionId_ChangedAt"
                ON "SubscriptionChanges" ("SubscriptionId", "ChangedAt");
            CREATE INDEX "IX_SubscriptionChanges_ChangedByUserId"
                ON "SubscriptionChanges" ("ChangedByUserId");

            -- Nullable bridge columns keep the v4 API working unchanged.
            ALTER TABLE "AkarnetConnections" ADD COLUMN "OrganizationId" uuid;
            ALTER TABLE "MonthlyReports" ADD COLUMN "OrganizationId" uuid;
            ALTER TABLE "AgencyClientLinks" ADD COLUMN "OrganizationId" uuid;

            -- Legacy ownership is one-user/one-taxi-customer. Backfill a distinct
            -- taxi organisation ONLY where there is evidence of a taxi account.
            -- Accounting-agency-only users remain without an organisation.
            INSERT INTO "Organizations" (
                "Id", "DisplayName", "OrganizationNumber", "LegalForm", "ProfileStatus", "CreatedAt"
            )
            SELECT u."Id", 'Åkeri – komplettera företagsuppgifter', NULL, NULL,
                   'needs_details', u."CreatedAt"
            FROM "Users" u
            WHERE EXISTS (SELECT 1 FROM "AkarnetConnections" a WHERE a."UserId" = u."Id")
               OR EXISTS (SELECT 1 FROM "MonthlyReports" r WHERE r."UserId" = u."Id")
               OR EXISTS (SELECT 1 FROM "AgencyClientLinks" l WHERE l."CustomerUserId" = u."Id");

            INSERT INTO "OrganizationMembers" (
                "Id", "OrganizationId", "UserId", "Role", "CreatedAt"
            )
            SELECT u."Id", o."Id", u."Id", 'owner', u."CreatedAt"
            FROM "Organizations" o JOIN "Users" u ON u."Id" = o."Id";

            INSERT INTO "OrganizationSubscriptions" (
                "Id", "OrganizationId", "PlanCode", "Status", "BillingInterval",
                "BillingProvider", "ProviderCustomerReference", "ProviderSubscriptionReference",
                "CurrentPeriodEnd", "CreatedAt", "UpdatedAt"
            )
            SELECT o."Id", o."Id", 'launch_free', 'active', 'none',
                   NULL, NULL, NULL, NULL, o."CreatedAt", o."CreatedAt"
            FROM "Organizations" o;

            INSERT INTO "SubscriptionChanges" (
                "Id", "SubscriptionId", "PreviousPlanCode", "NewPlanCode",
                "Reason", "ChangedByUserId", "ChangedAt"
            )
            SELECT o."Id", o."Id", NULL, 'launch_free', 'launch_grant', NULL,
                   o."CreatedAt"
            FROM "Organizations" o;

            UPDATE "AkarnetConnections" SET "OrganizationId" = "UserId"
            WHERE "OrganizationId" IS NULL;
            UPDATE "MonthlyReports" SET "OrganizationId" = "UserId"
            WHERE "OrganizationId" IS NULL;
            UPDATE "AgencyClientLinks" SET "OrganizationId" = "CustomerUserId"
            WHERE "OrganizationId" IS NULL;

            CREATE UNIQUE INDEX "IX_AkarnetConnections_OrganizationId"
                ON "AkarnetConnections" ("OrganizationId")
                WHERE "OrganizationId" IS NOT NULL;
            CREATE UNIQUE INDEX "IX_MonthlyReports_OrganizationId_Period_Source"
                ON "MonthlyReports" ("OrganizationId", "Period", "Source")
                WHERE "OrganizationId" IS NOT NULL;
            CREATE UNIQUE INDEX "IX_AgencyClientLinks_OrganizationId"
                ON "AgencyClientLinks" ("OrganizationId")
                WHERE "OrganizationId" IS NOT NULL
                AND "Status" IN ('pending_agency', 'pending_email', 'active');

            ALTER TABLE "AkarnetConnections"
                ADD CONSTRAINT "FK_AkarnetConnections_Organizations_OrganizationId"
                FOREIGN KEY ("OrganizationId") REFERENCES "Organizations" ("Id") ON DELETE RESTRICT;
            ALTER TABLE "MonthlyReports"
                ADD CONSTRAINT "FK_MonthlyReports_Organizations_OrganizationId"
                FOREIGN KEY ("OrganizationId") REFERENCES "Organizations" ("Id") ON DELETE RESTRICT;
            ALTER TABLE "AgencyClientLinks"
                ADD CONSTRAINT "FK_AgencyClientLinks_Organizations_OrganizationId"
                FOREIGN KEY ("OrganizationId") REFERENCES "Organizations" ("Id") ON DELETE RESTRICT;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Once financial data has been attached to organisations, an automatic
        // downgrade would lose ownership and audit information.
        throw new NotSupportedException(
            "V5 foundation is additive and must not be rolled back automatically.");
    }
}
