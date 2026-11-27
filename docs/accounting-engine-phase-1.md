# Taxora 2.0 — accounting engine and support

Product direction: one complete product for self-driving sole proprietors in taxi, normally no more than SEK 3m net turnover, initial scope without employees. K1 and cash accounting, calendar year. Free 2027, intended SEK 2,999/year from 2028; VAT-inclusive/exclusive price and transition terms not finalized. Agency collaboration remains optional. No removal of existing agency code.

## Phase 1 delivered in this branch

Pure, deterministic receipt-to-voucher **draft** core; independent of agency workflow. Reuse existing Organization and AccountingDocument IDs and document revision. Explicitly verified domestic SEK receipt, business-bank payment, payment date and deductible VAT. The initial account mapping is deliberately narrow; accounting expert validation remains required. Unsupported cases return stable rejection codes for review. No database/API/UI integration and no actual posting in this phase. Existing PostingSuggestion and SalesPosting remain suggestions only. Do not treat either approval as a ledger entry.

The factory does not establish that a payment happened, that an expense is deductible, or that VAT evidence is legally sufficient. The caller must enforce these checks against original documents and actual payment evidence before use. Manual verification cannot be replaced with AI output. Checks: dotnet run --project api/Taxora.Ledger.Checks/Taxora.Ledger.Checks.csproj.

## Next implementation gate: durable ledger

- Confirm Organization legal form, eligibility, method, fiscal year and opening balances.
- Owner-scoped APIs, explicit verified source snapshot, original hash, document revision and immutable payment evidence; no client-supplied tenant authority.
- Persist fiscal years, chart of accounts with version, vouchers and voucher lines in tenant scope. Unique source/event identity and transactional numbering; balance checks, precision, period validation and duplicate protection under concurrency.
- Draft and posted states must be distinct. Posted entries are append-only; corrections create linked correcting vouchers. Freeze source snapshot; prohibit deletion or changes to posted evidence. Durable history, retention, backups and exports. Verify against BFN requirements and accountant-reviewed examples before live use.
- First vertical acceptance test: verified receipt + actual paid amount/date -> draft -> explicit posting -> persisted journal/general ledger -> trace back to source. Repeat request must not duplicate it. Cross-tenant, period lock and concurrent posting tests mandatory. Do not enable posting in production until these gates pass.

## Admin is operational support, not an agency

Existing feature/admin-v1-preview (not merged into develop when inspected) includes an allowlisted, read-only staging exception queue for failed analysis or posting hints. Retain the separation; do not make that branch a dependency of the ledger.

Desired support workflow: filter failure type, status, organization and date; browse previous/next affected receipt, view original alongside extracted fields and failure reason, request customer clarification, retry a failed analysis when safe, or propose a correction. Distinguish extraction failure from missing evidence, unsupported accounting and posting failure. No automatic retries that spend AI credits repeatedly; claim/revision checks, idempotency and rate limits. No impersonation or direct mutation of posted records.

Original access is sensitive: before adding it, enforce dedicated admin authentication/MFA, least privilege, short-lived sessions, no-store responses, explicit support reason, durable append-only access log (actor, tenant, document, action, time, outcome), retention and access reviews. Check original integrity, use controlled safe previews; no storage keys or bulk download. Customer-visible accounting changes require a traceable workflow; admin never silently changes source records or bypasses accounting controls. Production enablement requires security and privacy review.

Support queue and ledger share stable error codes, not a dependency on agency approval or on an AI response. No admin changes are deployed by this branch.
