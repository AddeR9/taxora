# Retiring the Åkarnet browser worker safely

Manual `manual:` and migrated `archive:` reports are read from object storage; only historical `cloud:` documents use the private read-only legacy report transport. Customer and agency reads still validate organization ownership, expected byte length and SHA-256. No report metadata or files are deleted by this refactor.

## Inventory before removing the legacy transport

Run the API maintenance command against each explicitly selected database, using the existing database connection configuration:

```sh
dotnet run --project api/Taxora.Api/Taxora.Api.csproj -c Release -- --archive-inventory
```

This command only queries aggregate counts, does not start the API, contact the broker or object storage, migrate the database, or change records. The `legacy_remaining` count includes both `cloud:` references and unclassified older storage keys. Zero is necessary, but not proof that all archived objects are readable. Verify report downloads and calculation in both portals.

If legacy references remain, preserve the original worker volume and recovery credentials. With collection writers disabled and backups verified, use the existing `--archive-check` followed by explicitly authorized `--archive-apply` maintenance procedure. Do not remove the last readable copy of a report. Never run archive apply merely to test it against production.

Once all relevant environments are verified, remove the legacy compatibility transport and obsolete worker/browser code in a separate reviewed change. Historical database migrations are retained.
