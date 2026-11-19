-- TAXORA v4: preserve v3 users, Åkarnet links, login codes and existing reports.
-- BACK UP YOUR DATABASE FIRST. Run once against your local development database.
-- Production should use tracked EF Core migrations instead of EnsureCreated.
BEGIN;

CREATE TABLE IF NOT EXISTS "AccountingAgencies" (
    "Id" uuid NOT NULL PRIMARY KEY,
    "Name" character varying(160) NOT NULL,
    "OrganizationNumber" character varying(24) NOT NULL,
    "DirectoryStatus" character varying(32) NOT NULL,
    "CreatedAt" timestamp with time zone NOT NULL
);
CREATE INDEX IF NOT EXISTS "IX_AccountingAgencies_OrganizationNumber"
    ON "AccountingAgencies" ("OrganizationNumber");
CREATE INDEX IF NOT EXISTS "IX_AccountingAgencies_DirectoryStatus"
    ON "AccountingAgencies" ("DirectoryStatus");

CREATE TABLE IF NOT EXISTS "AgencyMembers" (
    "Id" uuid NOT NULL PRIMARY KEY,
    "AgencyId" uuid NOT NULL REFERENCES "AccountingAgencies"("Id") ON DELETE CASCADE,
    "UserId" uuid NOT NULL REFERENCES "Users"("Id") ON DELETE CASCADE,
    "Role" character varying(24) NOT NULL,
    "CreatedAt" timestamp with time zone NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS "IX_AgencyMembers_AgencyId_UserId"
    ON "AgencyMembers" ("AgencyId", "UserId");
CREATE INDEX IF NOT EXISTS "IX_AgencyMembers_UserId"
    ON "AgencyMembers" ("UserId");

CREATE TABLE IF NOT EXISTS "AgencyClientLinks" (
    "Id" uuid NOT NULL PRIMARY KEY,
    "CustomerUserId" uuid NOT NULL REFERENCES "Users"("Id") ON DELETE CASCADE,
    "AgencyId" uuid NULL REFERENCES "AccountingAgencies"("Id") ON DELETE RESTRICT,
    "InvitedEmailNormalized" character varying(254) NULL,
    "Status" character varying(32) NOT NULL,
    "CreatedAt" timestamp with time zone NOT NULL,
    "ActivatedAt" timestamp with time zone NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS "IX_AgencyClientLinks_CustomerUserId"
    ON "AgencyClientLinks" ("CustomerUserId")
    WHERE "Status" IN ('pending_agency', 'pending_email', 'active');
CREATE INDEX IF NOT EXISTS "IX_AgencyClientLinks_AgencyId_Status"
    ON "AgencyClientLinks" ("AgencyId", "Status");
CREATE INDEX IF NOT EXISTS "IX_AgencyClientLinks_InvitedEmailNormalized_Status"
    ON "AgencyClientLinks" ("InvitedEmailNormalized", "Status");
COMMIT;

-- LOCAL DEVELOPMENT ONLY: To list a firm after verifying its identity,
-- update its status manually using a concrete ID from your local database:
-- UPDATE "AccountingAgencies" SET "DirectoryStatus"='approved' WHERE "Id"='<agency uuid>';
