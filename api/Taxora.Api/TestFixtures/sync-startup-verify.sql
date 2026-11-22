DO $$
BEGIN
 IF NOT EXISTS (
   SELECT 1 FROM "SyncRuns"
   WHERE "Id" = '20000000-0000-4000-8000-000000000071'
     AND "State" = 'failed'
     AND "FailureCode" = 'worker_interrupted'
     AND "FinishedAt" IS NOT NULL
 ) THEN
   RAISE EXCEPTION 'Orphan Åkarnet sync was not reconciled before the API started';
 END IF;
END $$;
