-- Synthetic test data for an already-running V4 Taxora database.
-- All IDs and emails here are invented, not from actual taxi customers.
BEGIN;

INSERT INTO "Users" ("Id", "Email", "NormalizedEmail", "GoogleSubject", "CreatedAt") VALUES
('11111111-1111-4111-8111-111111111111', 'taxi@example.test', 'taxi@example.test', NULL, NOW()),
('22222222-2222-4222-8222-222222222222', 'accountant@example.test', 'accountant@example.test', NULL, NOW());

INSERT INTO "AccountingAgencies"
("Id", "Name", "OrganizationNumber", "DirectoryStatus", "CreatedAt") VALUES
('33333333-3333-4333-8333-333333333333', 'Example Accounting AB', '556000-0000', 'pending_review', NOW());

INSERT INTO "AgencyMembers" ("Id", "AgencyId", "UserId", "Role", "CreatedAt") VALUES
('44444444-4444-4444-8444-444444444444',
 '33333333-3333-4333-8333-333333333333',
 '22222222-2222-4222-8222-222222222222', 'owner', NOW());

INSERT INTO "AkarnetConnections"
("Id", "UserId", "ExternalAccountKey", "Status", "SessionSecretReference",
 "SessionVersion", "UpdatedAt", "LastAuthenticatedAt", "LastExportedAt") VALUES
('55555555-5555-4555-8555-555555555555',
 '11111111-1111-4111-8111-111111111111',
 NULL, 'pending_auth', NULL, 0, NOW(), NULL, NULL);

INSERT INTO "MonthlyReports"
("Id", "UserId", "Period", "Source", "Status", "CreatedAt") VALUES
('66666666-6666-4666-8666-666666666666',
 '11111111-1111-4111-8111-111111111111',
 '2026-10-01', 'akarnet', 'pending_review', NOW());

INSERT INTO "AgencyClientLinks"
("Id", "CustomerUserId", "AgencyId", "InvitedEmailNormalized",
 "Status", "CreatedAt", "ActivatedAt") VALUES
('77777777-7777-4777-8777-777777777777',
 '11111111-1111-4111-8111-111111111111',
 '33333333-3333-4333-8333-333333333333',
 NULL, 'active', NOW(), NOW());

INSERT INTO "ReportNotices"
("Id", "UserId", "Message", "CreatedAt", "ReadAt") VALUES
('88888888-8888-4888-8888-888888888888',
 '11111111-1111-4111-8111-111111111111',
 'Synthetic legacy notification', NOW(), NULL);

COMMIT;
