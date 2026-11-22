-- CI-only synthetic interrupted local run; verifies API startup reconciliation.
INSERT INTO "Organizations"
    ("Id", "DisplayName", "OrganizationNumber", "LegalForm", "ProfileStatus", "CreatedAt")
VALUES ('10000000-0000-4000-8000-000000000071',
        'CI återställning', NULL, NULL, 'needs_details', NOW());

INSERT INTO "SyncRuns"
    ("Id", "OrganizationId", "Provider", "Period", "Trigger", "State",
     "CreatedAt", "UpdatedAt")
VALUES ('20000000-0000-4000-8000-000000000071',
        '10000000-0000-4000-8000-000000000071',
        'akarnet', '2026-10-01', 'manual', 'awaiting_login',
        NOW() - INTERVAL '1 minute', NOW() - INTERVAL '1 minute');
