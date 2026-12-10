# Manual payment evidence

An explicitly owner-confirmed full outgoing payment on an eligible ordinary SEK receipt or invoice uses the existing Payment / SettlementDocument / PaymentAllocation model. The source record distinguishes owner testimony from a bank-backed settlement. A date is mandatory; neither invoice date nor bank booking date is assumed.

This is an isolated backend use case, not a portal endpoint. It creates no accounting event or ledger posting and does not change the monthly cost overview. It rejects stale, excluded, posted, complex and bank-linked documents, prepayments and partial payments.

A correction supplies the currently active allocation ID and a new payment/allocation identity. The old allocation is released and a replacement is appended in one serializable transaction; undo releases without replacement. Failed operations roll back. An owner can re-register on the same document revision after undo. Original evidence, confirmation and release actor/time remain stored. Existing accounting events block direct corrections; a future reversal workflow is required. Generic settlement writes cannot mutate manual sources or reallocate their documents. Tests cover concurrency and stale selections.

Before portal activation: coordinate legacy document revision updates and bank reconciliation, expose payment status and grouped confirmation, and verify posting/recognition policy. Do not promote owner testimony into a bank-verified source. No bank import is required.
