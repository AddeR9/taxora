# Ledger phase 3 — local-only posting preview

Added a small vertical slice: explicit calendar-year setup with a six-account illustrative chart, source lookup, manually confirmed domestic bank-paid receipt to durable journal, and full reversal in the same year with reason. The service uses the original hash/revision, owner scope, transaction and year lock. The database enforces an exact inverse of the original lines, one reversal, and a distinct voucher number. No replacement posting or cross-year correction yet.

**Do not use real accounting data.** Routes are absent outside Development and unless Ledger__EnableLocalPreview=true; Ledger__PreviewUserIds must contain a synthetic owner UUID with sole_proprietorship legal form. The local database and object store must be isolated. Manual payment reference is not independently bank-verified and no VAT eligibility engine exists. No production or staging enablement. No admin access to posting, no agency requirement. Existing document edits after posting are blocked by the database; existing portal error handling for this state needs work.

Routes under /api/ledger-preview:
- POST /years/{year}: { "confirmSoleTraderCashMethodAndK1": true }
- GET /documents/{id}: returns source revision and extracted metadata (not authoritative).
- POST /documents/{id}/post: revision, documentDate, paidOn, category, gross, deductibleVat, paymentReference, confirmed=true. The confirmation explicitly attests to domestic SEK, business-bank payment, source and deductible VAT. Actual original bytes are integrity-checked; the service cannot verify that confirmation.
- GET /years/{year}/journal
- GET /years/{year}/accounts/{account}
- POST /vouchers/{id}/reverse: postingDate, reason. No deletion, original remains visible.

Use the existing CSRF token for writes and a local authenticated allowlisted owner. Test against a disposable migrated DB, original storage and synthetic receipts. Remaining: real payment evidence/dedup, chart validation, opening balances, full corrective replacement and cross-year workflow, explicit period close history, permissions and document UI integration, original storage retention, tests of concurrent requests and all failure paths, then security/accounting review. CI failed on previous commits and logs were not retrievable; no claim of validated build or migrations.
