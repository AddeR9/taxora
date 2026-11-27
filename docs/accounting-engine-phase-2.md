# Ledger storage — phase 2 (draft)

Adds a SQL-owned PostgreSQL schema via the existing EF migration mechanism. It intentionally does not change the EF entity snapshot; the ledger uses explicit SQL for cross-row constraints and EF unmapped read projections. Existing documents and agency proposals are not imported as posted entries.

Tables: LedgerFiscalYears, LedgerAccounts, LedgerVouchers, LedgerVoucherLines. The first slice is deliberately receipt-only, calendar year, one voucher per source document. Header, lines and seal must be written in one transaction. A deferred constraint refuses incomplete or unbalanced vouchers; after sealing no line may be appended, updated or removed. Account and voucher references include organization/year. The receipt is linked by source ID, revision and hash, and the original metadata is frozen while a voucher exists. A year row lock serializes period locking with new vouchers. Unique voucher numbers and source IDs reject duplicate writes. Reversal/correction vouchers are not yet supported; do not allow real posting until they are.

The journal and account ledger views include sealed entries only. MovementBalance is cumulative net movement, not an actual account balance until opening balances are implemented. The read service is internal, not an API and does not itself authorize a caller. No automatic account seeding, fiscal-year setup, posting endpoint, payment matching, eligibility validation, source storage retention enforcement, chart validation, opening balances, correcting vouchers, or frontend in this increment. A full account chart is not implied by these tables.

Database triggers are safeguards against ordinary DML, not protection against a privileged database administrator or TRUNCATE. Production needs separately scoped DB credentials, audit, retention, object store backup/immutability, system documentation, tested restore, and accounting/security review. Do not treat this as a certified bookkeeping system.

Validation: existing v5 migration workflow + synthetic ledger SQL fixture. Previous CI was red with unavailable job logs; new CI must pass before any merge or deployment. 
