# Manual payment evidence, first increment

An explicitly owner-confirmed full outgoing payment on an eligible ordinary SEK receipt or invoice uses the existing Payment / SettlementDocument / PaymentAllocation model. The new source record distinguishes owner testimony from a bank-backed settlement. A date is mandatory; neither invoice date nor bank booking date is assumed.

This is an isolated backend use case, not a portal endpoint. It creates no accounting event or ledger posting and does not change the monthly cost overview. It rejects stale, excluded, posted, complex and already-linked documents, prepayments, partial payments and duplicate documents. Serializable writes retain actor, confirmation time and source revision.

Before portal activation: add the manual correction and re-registration lifecycle, coordinate legacy document revision updates and bank reconciliation, expose payment status and grouped confirmation, and verify posting/recognition policy. Do not promote owner testimony into a bank-verified source. No bank import is required.
