-- Synthetic accounts in isolated CI only.
INSERT INTO "Users" ("Id","Email","NormalizedEmail","GoogleSubject","CreatedAt") VALUES
('a8100000-0000-4000-8000-000000000001','admin-support-ci@example.test','admin-support-ci@example.test',NULL,NOW()),
('a8100000-0000-4000-8000-000000000002','admin-superadmin-ci@example.test','admin-superadmin-ci@example.test',NULL,NOW());
