-- Simulate a local Taxora database where earlier branches already added
-- account-profile columns manually, outside EF's current migration history.
-- All records are synthetic; this test never touches a customer database.
BEGIN;
ALTER TABLE "Users" ADD COLUMN "FirstName" character varying(80);
ALTER TABLE "Users" ADD COLUMN "LastName" character varying(80);
ALTER TABLE "Organizations" ADD COLUMN "SelectedReportingCenterId" character varying(48);

UPDATE "Users" SET "FirstName" = 'Tidigare', "LastName" = 'Sparat'
WHERE "Id" = '11111111-1111-4111-8111-111111111111';
UPDATE "Organizations" SET "SelectedReportingCenterId" = 'akarnet'
WHERE "Id" = '11111111-1111-4111-8111-111111111111';
COMMIT;
