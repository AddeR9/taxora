# Manual payment evidence

An explicitly owner-confirmed full outgoing payment on an eligible ordinary SEK receipt or invoice uses the existing Payment / SettlementDocument / PaymentAllocation model. The source record distinguishes owner testimony from a bank-backed settlement. A date is mandatory; neither invoice date nor bank booking date is assumed.

This is an isolated backend use case, not a portal endpoint. It creates no accounting event or ledger posting and does not change the monthly cost overview. It rejects stale, excluded, posted, complex and bank-linked documents, prepayments and partial payments.

A correction supplies the currently active allocation ID and a new payment/allocation identity. The old allocation is released and a replacement is appended in one serializable transaction; undo releases without replacement. Failed operations roll back. An owner can re-register on the same document revision after undo. Original evidence, confirmation and release actor/time remain stored. Existing accounting events block direct corrections; a future reversal workflow is required. Generic settlement writes cannot mutate manual sources or reallocate their documents. Tests cover concurrency and stale selections.

Before portal activation: coordinate legacy document revision updates and bank reconciliation, expose payment status and grouped confirmation, and verify posting/recognition policy. Do not promote owner testimony into a bank-verified source. No bank import is required.

## Internal payment status

PaymentStatusPolicy derives Paid / PartiallyPaid from active allocations, Unknown when no current evidence exists, and Unpaid only from an explicit current document-scoped confirmation with no active payments. An assertion superseded by later payment or release history cannot become current again. Invalid snapshots and contradictory evidence are errors, not customer-facing payment statuses. Unallocated gross is not a verified outstanding debt. No new database status column or portal label. Explicit unpaid confirmation storage/authorization and production status query are future integration work; the manual write adapter still supports only full payments. Keep the agreed portal design, use the three-dot menu for edits, and ask plain-language questions only when needed.

## AI-extracted document payment proposals

The document analyzer may extract a single explicitly completed full payment (date, amount, basis). The pure policy rejects uncertain/test/non-SEK/partial/mismatched evidence and separates invoice issue/due dates from paid dates. Proposals are stored in the existing posting hint JSON, anchored to document kind/date/gross. The internal DocumentAssessment.ProposePayment method revalidates the current eligible document and rejects future dates; old hints with only payment method provide no proposal. No automatic Payment, allocation, accounting event, ledger posting, status change, or portal UI. A later owner-confirmation workflow must read the current revision, check existing payment/duplicate history and use the manual settlement lifecycle. Real-document AI accuracy has not yet been validated.
