-- Fail CI if legacy taxi data or agency permissions were lost,
-- or if free users were given any billing provider or charge interval.
DO $$
DECLARE
    owner_id uuid := '11111111-1111-4111-8111-111111111111';
    agency_user_id uuid := '22222222-2222-4222-8222-222222222222';
BEGIN
    IF (SELECT COUNT(*) FROM "Organizations" WHERE "Id" = owner_id
       AND "ProfileStatus" = 'needs_details'
       AND "OrganizationNumber" IS NULL) <> 1 THEN
        RAISE EXCEPTION 'Taxi organisation was not backfilled as an unverified profile';
    END IF;
    IF (SELECT COUNT(*) FROM "Organizations" WHERE "Id" = agency_user_id) <> 0 THEN
        RAISE EXCEPTION 'Accounting-only user incorrectly became a taxi organisation';
    END IF;
    IF (SELECT COUNT(*) FROM "OrganizationMembers" WHERE "OrganizationId" = owner_id
        AND "UserId" = owner_id AND "Role" = 'owner') <> 1 THEN
        RAISE EXCEPTION 'Taxi owner membership was not backfilled';
    END IF;
    IF (SELECT COUNT(*) FROM "OrganizationSubscriptions" WHERE "OrganizationId" = owner_id
        AND "PlanCode" = 'launch_free' AND "Status" = 'active'
        AND "BillingInterval" = 'none' AND "BillingProvider" IS NULL
        AND "ProviderCustomerReference" IS NULL
        AND "ProviderSubscriptionReference" IS NULL
        AND "CurrentPeriodEnd" IS NULL) <> 1 THEN
        RAISE EXCEPTION 'Free plan missing or billing wrongly activated';
    END IF;
    IF (SELECT COUNT(*) FROM "SubscriptionChanges" WHERE "SubscriptionId" = owner_id
        AND "NewPlanCode" = 'launch_free' AND "Reason" = 'launch_grant') <> 1 THEN
        RAISE EXCEPTION 'Initial free plan history was lost';
    END IF;
    IF (SELECT COUNT(*) FROM "AkarnetConnections" WHERE "Id" =
        '55555555-5555-4555-8555-555555555555'
        AND "UserId" = owner_id AND "OrganizationId" = owner_id
        AND "Status" = 'pending_auth') <> 1 THEN
        RAISE EXCEPTION 'Old Åkarnet connection was lost or mis-owned';
    END IF;
    IF (SELECT COUNT(*) FROM "MonthlyReports" WHERE "Id" =
        '66666666-6666-4666-8666-666666666666'
        AND "UserId" = owner_id AND "OrganizationId" = owner_id
        AND "Period" = '2026-10-01' AND "Source" = 'akarnet') <> 1 THEN
        RAISE EXCEPTION 'Old monthly report lost or changed owner';
    END IF;
    IF (SELECT COUNT(*) FROM "AgencyClientLinks" WHERE "Id" =
        '77777777-7777-4777-8777-777777777777'
        AND "CustomerUserId" = owner_id AND "OrganizationId" = owner_id
        AND "Status" = 'active') <> 1 THEN
        RAISE EXCEPTION 'Agency customer link was lost';
    END IF;
    IF (SELECT COUNT(*) FROM "AgencyMembers" WHERE "UserId" = agency_user_id
        AND "AgencyId" = '33333333-3333-4333-8333-333333333333') <> 1 THEN
        RAISE EXCEPTION 'Accounting agency member was lost';
    END IF;
    IF (SELECT COUNT(*) FROM "ReportNotices" WHERE "Id" =
        '88888888-8888-4888-8888-888888888888'
        AND "UserId" = owner_id) <> 1 THEN
        RAISE EXCEPTION 'Existing notifications were lost';
    END IF;
END
$$;
SELECT 'V4 to V5 legacy backfill validated' AS result;
