-- Test upgrading a previously customized local database without
-- overwriting names, reporting-center choice or existing report records.
DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM "Users"
        WHERE "Id" = '11111111-1111-4111-8111-111111111111'
          AND "FirstName" = 'Tidigare'
          AND "LastName" = 'Sparat'
    ) THEN
        RAISE EXCEPTION 'Pre-existing profile names changed during migration';
    END IF;
    IF NOT EXISTS (
        SELECT 1 FROM "Organizations"
        WHERE "Id" = '11111111-1111-4111-8111-111111111111'
          AND "SelectedReportingCenterId" = 'akarnet'
    ) THEN
        RAISE EXCEPTION 'Pre-existing reporting center was overwritten';
    END IF;
END
$$;
SELECT 'Existing profile columns and values preserved' AS result;
