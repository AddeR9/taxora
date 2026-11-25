DO $$
BEGIN
 IF NOT EXISTS (
   SELECT 1 FROM "SyncRuns"
   WHERE "Id" = '20000000-0000-4000-8000-000000000071'
     AND "State" = 'failed'
     AND "FailureCode" = 'collection_retired'
     AND "FinishedAt" IS NOT NULL
 ) THEN
   RAISE EXCEPTION 'Retired Åkarnet collection was not closed before the API started';
 END IF;
END $$;
