-- Synthetic, isolated migration regression check for SyncRuns.
-- No production data and no external Åkarnet identity is used.
BEGIN;

INSERT INTO "Organizations"
    ("Id", "DisplayName", "OrganizationNumber", "LegalForm", "ProfileStatus", "CreatedAt")
VALUES
    ('10000000-0000-4000-8000-000000000001',
     'CI Åkeri', NULL, NULL, 'needs_details', NOW());

INSERT INTO "SyncRuns"
    ("Id", "OrganizationId", "Provider", "Period", "Trigger", "State",
     "FailureCode", "CreatedAt", "UpdatedAt", "FinishedAt")
VALUES
    ('20000000-0000-4000-8000-000000000001',
     '10000000-0000-4000-8000-000000000001',
     'akarnet', '2026-10-01', 'first_connection', 'queued',
     NULL, NOW(), NOW(), NULL);

DO $$
BEGIN
    -- Can't run two concurrent jobs for one tenant/provider/month.
    BEGIN
        INSERT INTO "SyncRuns" (
            "Id", "OrganizationId", "Provider", "Period", "Trigger",
            "State", "CreatedAt", "UpdatedAt"
        ) VALUES (
            '20000000-0000-4000-8000-000000000002',
            '10000000-0000-4000-8000-000000000001',
            'akarnet', '2026-10-01', 'scheduled', 'fetching', NOW(), NOW()
        );
        RAISE EXCEPTION 'Expected duplicate active-job rejection';
    EXCEPTION
        WHEN unique_violation THEN NULL;
    END;

    -- Impossible states can't masquerade as real progress.
    BEGIN
        INSERT INTO "SyncRuns" (
            "Id", "OrganizationId", "Provider", "Period", "Trigger",
            "State", "CreatedAt", "UpdatedAt"
        ) VALUES (
            '20000000-0000-4000-8000-000000000003',
            '10000000-0000-4000-8000-000000000001',
            'akarnet', '2026-11-01', 'scheduled', 'pretend_completed', NOW(), NOW()
        );
        RAISE EXCEPTION 'Expected invalid-state rejection';
    EXCEPTION
        WHEN check_violation THEN NULL;
    END;

    -- An arbitrary or nonexistent organization cannot own a job.
    BEGIN
        INSERT INTO "SyncRuns" (
            "Id", "OrganizationId", "Provider", "Period", "Trigger",
            "State", "CreatedAt", "UpdatedAt"
        ) VALUES (
            '20000000-0000-4000-8000-000000000004',
            '10000000-0000-4000-8000-000000000999',
            'akarnet', '2026-10-01', 'scheduled', 'queued', NOW(), NOW()
        );
        RAISE EXCEPTION 'Expected nonexistent-organization rejection';
    EXCEPTION
        WHEN foreign_key_violation THEN NULL;
    END;
END
$$;

-- Completed runs are retained as history and retries for the same month
-- can subsequently be added (no immutable one-job-per-month restriction).
UPDATE "SyncRuns"
SET "State" = 'completed', "FinishedAt" = NOW(), "UpdatedAt" = NOW()
WHERE "Id" = '20000000-0000-4000-8000-000000000001';

INSERT INTO "SyncRuns"
    ("Id", "OrganizationId", "Provider", "Period", "Trigger", "State",
     "CreatedAt", "UpdatedAt")
VALUES
    ('20000000-0000-4000-8000-000000000005',
     '10000000-0000-4000-8000-000000000001',
     'akarnet', '2026-10-01', 'automatic_retry', 'queued', NOW(), NOW());

DO $$
BEGIN
    IF (SELECT COUNT(*) FROM "SyncRuns" WHERE "OrganizationId" =
      '10000000-0000-4000-8000-000000000001') <> 2 THEN
        RAISE EXCEPTION 'Expected one finished run and one retry';
    END IF;
END $$;

ROLLBACK;
SELECT 'SyncRun constraints and retry behaviour validated' AS result;
