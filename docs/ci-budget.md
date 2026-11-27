# CI budget and quality gates

GitHub Actions included minutes were exhausted in November 2026. Billing is managed by the repository owner; this change does not alter billing or purchase minutes.

- All seven workflows cancel superseded runs of the same workflow and PR/ref.
- Cache NuGet packages based on project/config files; restore and compile still run.
- Cache root npm downloads in frontend workflows; npm ci still enforces the lockfile. The separate Åkarnet bridge has no committed lockfile and is unchanged except for concurrency.
- The broad Åkarnet cloud check still runs API compilation, fresh database migration, proxy smoke, worker unit tests and frontend build on draft PRs. Expensive worker Docker build, real login/browser tests and web Docker build run on non-draft PRs and manual dispatch. The ready_for_review event reruns the workflow. Do not merge based on draft results.
- All existing ledger, migration and PWA checks remain in place. Added missing lockfile path triggers for staging and PWA.
- Before merging PR #42: confirm all relevant workflows are green on the latest head after marking ready for review, review both migration and reversal test output, and complete ledger-specific security/accounting review. No bypass of required checks.

Savings depend on cache hits, change patterns, and the number of cancelled runs; no estimate is measured yet. If quota is blocked, rerun failed jobs after the allowance resets or after the owner independently approves a budget.
