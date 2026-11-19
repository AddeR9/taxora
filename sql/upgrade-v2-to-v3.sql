-- DEV-ONLY additive upgrade for existing Taxora v2 PostgreSQL database.
CREATE TABLE IF NOT EXISTS "AkarnetConnections" (
    "Id" uuid NOT NULL PRIMARY KEY,
    "UserId" uuid NOT NULL REFERENCES "Users" ("Id") ON DELETE CASCADE,
    "ExternalAccountKey" character varying(200),
    "Status" character varying(32) NOT NULL,
    "SessionSecretReference" character varying(300),
    "SessionVersion" bigint NOT NULL,
    "UpdatedAt" timestamptz NOT NULL,
    "LastAuthenticatedAt" timestamptz,
    "LastExportedAt" timestamptz
);
CREATE UNIQUE INDEX IF NOT EXISTS "IX_AkarnetConnections_UserId" ON "AkarnetConnections" ("UserId");
CREATE UNIQUE INDEX IF NOT EXISTS "IX_AkarnetConnections_ExternalAccountKey" ON "AkarnetConnections" ("ExternalAccountKey");
CREATE TABLE IF NOT EXISTS "MonthlyReports" (
    "Id" uuid NOT NULL PRIMARY KEY,
    "UserId" uuid NOT NULL REFERENCES "Users" ("Id") ON DELETE CASCADE,
    "Period" date NOT NULL,
    "Source" character varying(32) NOT NULL,
    "Status" character varying(32) NOT NULL,
    "CreatedAt" timestamptz NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS "IX_MonthlyReports_UserId_Period_Source" ON "MonthlyReports" ("UserId", "Period", "Source");
CREATE TABLE IF NOT EXISTS "ReportNotices" (
    "Id" uuid NOT NULL PRIMARY KEY,
    "UserId" uuid NOT NULL REFERENCES "Users" ("Id") ON DELETE CASCADE,
    "Message" character varying(400) NOT NULL,
    "CreatedAt" timestamptz NOT NULL,
    "ReadAt" timestamptz
);
CREATE INDEX IF NOT EXISTS "IX_ReportNotices_UserId_CreatedAt" ON "ReportNotices" ("UserId", "CreatedAt");
