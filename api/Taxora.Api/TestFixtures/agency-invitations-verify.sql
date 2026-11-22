-- Non-destructive smoke test for firm-initiated invitations.
-- This transaction is rolled back in both fresh and upgraded CI databases.
BEGIN;

INSERT INTO "AccountingAgencies"
    ("Id", "Name", "OrganizationNumber", "DirectoryStatus", "CreatedAt")
VALUES ('b1b1b1b1-1111-4111-8111-111111111111',
        'CI testbyrå', 'CI-AGENCY', 'pending_review', now());

-- A future customer can be invited before their Taxora account exists.
INSERT INTO "AgencyClientLinks"
    ("Id", "CustomerUserId", "OrganizationId", "AgencyId",
     "InvitedCustomerEmailNormalized", "Status", "CreatedAt")
VALUES ('b2b2b2b2-2222-4222-8222-222222222222', NULL, NULL,
        'b1b1b1b1-1111-4111-8111-111111111111',
        'future-customer@example.test', 'pending_customer', now());

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM "AgencyClientLinks"
        WHERE "Id" = 'b2b2b2b2-2222-4222-8222-222222222222'
          AND "CustomerUserId" IS NULL
          AND "OrganizationId" IS NULL
          AND "Status" = 'pending_customer'
    ) THEN
        RAISE EXCEPTION 'An invitation must not grant access or create a customer organisation.';
    END IF;

    BEGIN
        INSERT INTO "AgencyClientLinks"
            ("Id", "AgencyId", "InvitedCustomerEmailNormalized", "Status", "CreatedAt")
        VALUES ('b3b3b3b3-3333-4333-8333-333333333333',
                'b1b1b1b1-1111-4111-8111-111111111111',
                'future-customer@example.test', 'pending_customer', now());
        RAISE EXCEPTION 'Duplicate pending customer invitation was accepted.';
    EXCEPTION WHEN unique_violation THEN
        NULL; -- Expected; at most one pending invitation per recipient.
    END;
END $$;

ROLLBACK;
