-- Taxora v5: independent, durable period requests. Run ONCE after backing up.
-- Safe for existing v4 DB: additive only. No data is deleted.
BEGIN;
CREATE TABLE IF NOT EXISTS "ReportSyncJobs" (
  "Id" uuid NOT NULL PRIMARY KEY,
  "UserId" uuid NOT NULL REFERENCES "Users" ("Id") ON DELETE CASCADE,
  "Source" character varying(32) NOT NULL,
  "Period" date NOT NULL,
  "Status" character varying(32) NOT NULL,
  "RequestSource" character varying(24) NOT NULL,
  "RequestedAt" timestamp with time zone NOT NULL,
  "UpdatedAt" timestamp with time zone NOT NULL,
  "LastAttemptAt" timestamp with time zone NULL,
  "CompletedAt" timestamp with time zone NULL,
  "AttemptCount" integer NOT NULL DEFAULT 0,
  "LastErrorCode" character varying(64) NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS "IX_ReportSyncJobs_UserId_Source_Period"
  ON "ReportSyncJobs" ("UserId", "Source", "Period");
CREATE INDEX IF NOT EXISTS "IX_ReportSyncJobs_Status_UpdatedAt"
  ON "ReportSyncJobs" ("Status", "UpdatedAt");
COMMIT;
