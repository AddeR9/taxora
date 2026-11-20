-- Taxora v6: Profile + extensible reporting-center connections.
-- This is additive: preserves existing users, Åkarnet connections, reports and agency links.
-- BACKUP FIRST and verify which container/DB your Windows API actually uses.
BEGIN;
ALTER TABLE "Users" ADD COLUMN IF NOT EXISTS "FirstName" character varying(80);
ALTER TABLE "Users" ADD COLUMN IF NOT EXISTS "LastName" character varying(80);
ALTER TABLE "Users" ADD COLUMN IF NOT EXISTS "PreferredReportingCenterId" character varying(48);

-- New provider-specific connectors use this table.
-- Do NOT duplicate existing Åkarnet cookies/credentials into this table;
-- the legacy "AkarnetConnections" remains authoritative until a tested migration.
CREATE TABLE IF NOT EXISTS "ReportingCenterConnections" (
  "Id" uuid NOT NULL PRIMARY KEY,
  "UserId" uuid NOT NULL REFERENCES "Users" ("Id") ON DELETE CASCADE,
  "ProviderId" character varying(48) NOT NULL,
  "Status" character varying(32) NOT NULL,
  "ExternalAccountKey" character varying(200),
  "SessionSecretReference" character varying(300),
  "UpdatedAt" timestamp with time zone NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS "IX_ReportingCenterConnections_UserId_ProviderId"
 ON "ReportingCenterConnections" ("UserId","ProviderId");
CREATE UNIQUE INDEX IF NOT EXISTS "IX_ReportingCenterConnections_ProviderId_ExternalAccountKey"
 ON "ReportingCenterConnections" ("ProviderId","ExternalAccountKey");
COMMIT;
