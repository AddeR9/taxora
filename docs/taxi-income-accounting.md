# Taxi income accounting — pilot boundary

## Implemented

- Existing Åkarnet source reader and stored Uber/Bolt parser results feed an
  organization-scoped read-only Application overview. The Åkarnet reader
  verifies original bytes; platform JSON is previously extracted report data,
  not a reverified original or payment source.
- Missing, excluded, malformed, duplicate and overlapping sources cannot be
  treated as recognized revenue. Multiple sources in a selected month are
  shown separately; no complete sales total is inferred. Existing document
  removal/undo controls remain the human override; no extra confirmation.
- The overview checks existing journal entries and reversal/replacement history
  by source ID and flags legacy postings. This is history awareness, not new
  journal admission, and does not prove that all recognized events were found.
- Pure event-level policies preview direct Swedish passenger fares (6% output
  VAT), intermediary collection into a verified clearing account, a verified
  domestic fully deductible fee offset (25% VAT) and a payout transfer. All
  require independent scoped evidence, no prior recognition and an open
  period. The event date is not inferred from the report month or payout.
- Exact-reference, amount and bounded-date payout matching policy requires an
  independently verified settlement and available business bank credit. It
  does not infer a payout from a monthly summary, or create a bank link. A batch
  matcher suppresses competing settlements for a single credit. A narrow full
  clearing plan verifies collection = fee + payout, distinct event IDs, bank
  credit date and a zero clearing balance. Cross-year previews require explicit
  year-end evidence. The plan is still advisory and requires atomic reservation
  before registration.
- The month accordion has an optional, read-only status panel. It is gated by
  CashAccounting:TaxiIncomeReadEnabled (default off), Staging:PreviewPassword,
  and CashAccounting:PreviewOrganizationId. No writer is registered.

## Open boundaries before financial activation

The current monthly files do not establish event-level collection timestamps,
payout references, platform fee invoices, offsets, coverage or prior
recognition across providers. Trusted production adapters for those facts,
bank-credit reservation across competing settlements and the event identity
ledger are still required. The preview/matching policies are tested in isolation
and are not called by the monthly read adapter. Actual platform fee VAT may
involve foreign/reverse-charge treatment; the domestic fee example is not an
assumption about Uber/Bolt. Mixed receipts, tips, incentives, BOM, refunds,
partial payments, year-end and currency conversion are outside this first
preview scope.

Existing JournalEntry/AccountingEvent admission is one gross settlement of one
document allocation and expense-oriented. It cannot safely register these
multi-event flows or reuse the expense-only replacement path. A separate
explicit journal admission design, append-only reversal/replacement policy,
atomic unique recognition and persistence integration are required before
posting. The read-only overview deliberately offers no book/confirm button.
No migrations, writes, posting flags, existing monthly totals or production
deployment changes in this pilot.

Official tax guidance:
- Skatteverket: https://www.skatteverket.se/foretag/moms/momssatser.4.58d555751259e4d66168000409.html
- BFN: https://www.bfn.se/redovisningsregler/vagledningar/

## Bank credit adapter

The internal FindTaxiPayouts use case reads real imported bank credits through
EfTaxiPayoutBankSource, scoped to a member organization and a bounded consistent
snapshot. It checks active links, prior bank settlement claims and any review;
no claim is overwritten. A complete exact bank description may only be compared
to an independently established expected reference. No expected references
are currently derived from monthly reports. Mapped accounts 1930–1939 are
preserved and the clearing plan rejects a different payout account. Unknown
mapping, competing rows and oversized snapshots are not auto-selected.
No HTTP route calls this internal use case yet; a provider settlement evidence
adapter and atomic reservations are still required. Fake-source checks cover
scope, mapping, ambiguity and malformed snapshots; live PostgreSQL behavior
has not yet been verified for this adapter.

## Stable event identity persistence

Migration 20261213180000_TaxiIncomeIdentities creates an empty immutable registry
for stable provider event identities. Uniqueness is scoped to organization,
provider, provider account, event kind and external event key, independent of
file revision and month. Internal serializable batch reservation validates
owner scope and current source revision. Same-source/evidence retries return
the stored identity; changed evidence blocks the batch pending an audited
supersession design. Database triggers prevent mutation, enforce owner/source
scope and reject stale source inserts. Keys are opaque printable ASCII; provider
adapters must supply real canonical identities, never hashes of date/amount or
monthly reports. No automatic backfill, HTTP route, runtime caller, journal entry
or bank reservation is introduced. This registry does not establish recognition
or cross-provider overlap. Its migration and concurrency checks run only
in the existing disposable populated-upgrade CI database. The old staging
migration allowlist is intentionally unchanged; a separate reviewed rollout
is required before applying this migration to staging.

## Payout reservation boundary

Migration 20261213190000_TaxiPayoutReservations introduces an owner-scoped,
releasable pre-posting reservation. The database binds a stored payout event
identity to exactly one positive business bank credit, current report revision,
exact expected reference, amount, date window and saved bank mapping. Active
identity and bank transaction uniqueness are enforced by partial indexes;
release preserves history. The bank reader suppresses active reservations.
Legacy bank review/link/settlement inserts are guarded on positive credits.
The internal store does not register journal entries. A trusted provider
adapter must still establish the expectation, event identity and all competing
settlements. Reservation is not evidence that the underlying fare or fee is
recognized; the current monthly report parsers cannot establish that. No API,
background worker, or automatic booking path calls the store. A future journal
admission must prohibit release after consumption and atomically consume the
reservation in the same transaction. Both new migrations require reviewed rollout.

## Current bank evidence and journal draft orchestration

EfTaxiPayoutEvidenceReader checks the active reservation, current provider
identity/revision, full matching bank window, account mapping and prior bank
claims in one repeatable-read snapshot. A released or newly ambiguous bank
credit never supplies evidence. The internal PrepareTaxiSettlement use case
combines independently supplied event-level provider facts with this bank
snapshot, persisted event identities, current cash/VAT profile and fiscal
periods, producing event-level balanced journal drafts only. Existing legacy
journal or source posting history blocks this pilot. Cross-year settlement
preparation is deliberately excluded. No API accepts the event facts. No
provider adapter currently supplies verified collection/fee/overlap facts;
no draft is a durable posting or permission to register. The actual journal
still requires a generalized admission and correction model sharing the
existing registration sequence. Do not synthesize expense allocations to
bypass that model. PostgreSQL checks cover bank evidence, release and later
ambiguous import; orchestration uses synthetic trusted facts in tests.

## Staging rollout for migrations 53–54

This is a manual, operator-controlled rollout, not automatic startup migration.
The staging API follows develop; it may deploy as soon as the PR is merged.
Keep the API in its existing staging-only accounting maintenance mode and stop
any other writers before changing schema. Take and verify a fresh database
backup after quiescence. Use the exact reviewed feature or merge commit for
both the migration inventory and the one-shot migrator. Confirm that inventory
reports applied=52, pending=2, exact_prefix=True, with precisely the two taxi
income migrations, and the historical merchant schema is valid.

New explicit command: dotnet Taxora.Api.dll --staging-taxi-income-migrate
Requires CashAccounting__AllowStagingTaxiIncomeUpgrade=true and the existing
exact staging environment ID. It refuses any other migration baseline or
pending list, and checks all 54 migrations afterward. The existing upgrade
flag and earlier maintenance command do not authorize this upgrade.
If migration fails or only one migration applies, do not bypass the guard
with a general migrator; inspect the actual history and review a recovery plan.
After success, disable the new opt-in and rerun --migration-inventory. Restore
the API only after checking applied=54, pending=0 and the desired commit.
Keep payment writes and taxi income read pilot settings disabled unless
separately approved; no financial journal writer is enabled by these migrations.
Verify health, monthly overview, existing expense workflow and journal read
with the designated staging test organization. Never reset customer data.

## Definitive journal admission: narrow internal pilot

Migration 55 (TaxiJournalRegistration) adds one immutable typed settlement row
and deterministic journal header/line views. It uses the existing shared
JournalRegistrationNumbers allocator and existing journal reader, not a second
ledger or fabricated expense allocation. The whole collection, optional domestic
fee and payout register in one serializable transaction. SQL revalidates the
current profile, period, event identities, source revision, exact bank evidence,
owner, and registration-number integrity. Consumed reservations cannot be released.
The pilot admits only one full platform settlement/report per open month with no
other income source in that month, positive fare VAT and positive VAT for any
fee. It deliberately excludes Åkarnet direct payments, foreign fees, mixed/tips,
partial and cross-month cases. The trusted event facts remain a separate adapter
contract; a monthly PDF or bank description does not establish them. No HTTP
writer, runtime caller, automatic booking, or UI confirmation control is added.
Corrections and safe lifecycle of a posted source still require implementation
before any financial activation. New raw-SQL storage is deliberately internal
like the existing registration-number registry; no EF mapped entity is added.
Test fixtures use explicitly synthetic facts only. Migration 55 is not included
in the existing staging allowlist and must not be deployed without review.

The populated fixture first registers an existing expense, then verifies taxi
entries receive numbers 2–4 in the same journal. Posted source provenance is
protected by a narrow database guard until the audited income correction path
is implemented; this is not a new confirmation requirement for unposted items.

## Audited full withdrawal (migration 56)

Internal ReverseTaxiJournal admits exactly one full reversal of a registered
settlement, with a reason, owner, explicit date and expected still-open period.
The original month must be unchanged and the date cannot precede the payout
or be in the future. All original lines are inverted through immutable views;
new shared registration numbers link to each original. No refund is asserted,
no original row is overwritten, no reservation is released. The reversal is an
unresolved reconciliation exception; the original month cannot be locked until
a reviewed replacement/reassignment workflow exists. This deliberately does not
solve corrected provider evidence, cross-period VAT corrections or replacement
of a real bank receipt. No endpoint, automation or new UI button activates it.
Both migrations remain unapplied in staging and need explicit rollout review.

## Account-only replacement (migration 57)

Internal ReplaceTaxiJournal admits exactly one complete replacement after a
full reversal, limited to verified changed sales/fee account mappings with
identical original economic amounts, dates, VAT, clearing account and bank
movement. The explicit correction date stays in the same open month. It
rechecks source overlap and the consumed bank evidence; no new payment is
created and the reservation cannot be released. The original, reversal and
replacement have linked immutable entries in the shared sequence. The
unresolved-reversal period guard is cleared only by a successful replacement;
this is not a statutory close or general reconciliation guarantee. Tests
verify the original expense, all nine taxi journal entries, exact net account
balances, one concurrent winner and the period lock. No production caller,
HTTP endpoint or automatic booking. Corrected amounts, VAT, evidence, bank
reassignment and subsequent corrections of a replacement remain unsupported.

## Real monthly-source verification

The existing staging-only income overview now verifies the original Uber/Bolt
PDF length, SHA-256, tenant object key and exact production parser result against
the stored extraction. It caps original reads at 25 MiB per file and 50 MiB per
monthly request. Missing, changed, unreadable or stale parser output stays a
source-review exception. Valid platform reports are explicitly marked as
missing independent settlement evidence, not payment-confirmed. Original
integrity establishes the stored bytes, not provider authenticity or correct
payment/tax treatment. No event IDs or payout references are inferred.

## Internal end-to-end admission

RunTaxiIncomeAccounting receives source identity/revision only and consults a
trusted evidence port. The currently registered monthly adapter shares the
portal decision policy and cannot produce verified event facts. Automation is
default-off and the atomic writer is not registered in API. A future adapter
must establish actual provider account/event keys, payment dates, distinct
coverage, account treatment and the independent settlement reference. No
browser/AI verification flags authorize the command.

For a trusted complete narrow-pilot settlement the internal infrastructure
writer matches the bank, registers stable identities, reserves the payout,
revalidates period/profile/source/evidence and registers all journal entries
inside one serializable transaction. Failure rolls back new claims and numbers.
Existing source revision/exclusion is rechecked as human override. Existing
registered/reversed/replaced history is terminal, never a new sale. A separate
verified provider-event adapter and rollout policy remain necessary to enable
runtime automation. Synthetic PostgreSQL checks exercise the full write chain,
late rollback, missing match, disabled automation, stale human edits, retry,
concurrency, exact journal and subsequent correction. This is not a production
integration test against real provider event exports.

The one-settlement monthly pilot also requires the independently established
fare and fee events to agree exactly with the corresponding reported amounts.
Known nonzero tips, incentives, other income and inconsistent fare/fee VAT
components are outside the pilot. This conservative comparison prevents a
balanced partial settlement consuming the complete monthly report. It is not
evidence of complete coverage or a provider-specific tax interpretation.

## Foreign service fees and cross-month clearing (read-only)

TaxiForeignFeeVatPolicy assesses an independently verified foreign platform
service invoice in SEK under the Swedish 25% reverse-charge main rule with
full input VAT deduction. It requires verified supplier VAT territory, buyer
and supplier status, invoice, zero supplier-charged VAT, treatment, full
deduction, currency/base, no prior VAT recognition and independently established
tax recognition date in an open scoped period. It outputs proposed VAT fields
21 (other EU VAT territory) or 22 (outside), 30 and 48; amounts remain separate
from the payout. It does not generate journal lines or submit a return. Missing
facts, nonzero supplier VAT, FX, partial/no deduction and cross-year cases
are blocked. No inference from provider brand or report date.

Official references (checked 2026-12-13):
- https://www.skatteverket.se/foretagochorganisationer/moms/kopavarorochtjanster/inkopfranandraeulander/kopatjansterfranandraeulander.4.361dc8c15312eff6fd1d011.html
- https://www.skatteverket.se/foretagochorganisationer/moms/kopavarorochtjanster/inkopfranlanderutanforeu/kopatjansterfranlanderutanforeu.4.361dc8c15312eff6fd33a46.html
- https://www.skatteverket.se/foretag/moms/deklareramoms/narskajagdeklareramoms.html
- https://www.skatteverket.se/foretag/moms/deklareramoms/fyllaimomsdeklarationen.4.3a2a542410ab40a421c80004214.html

The existing domestic settlement preparation now includes an exact monthly
roll-forward of that settlement's clearing-account contribution, including
empty intervening months. It retains each independently verified event date
and fiscal period revision, rejects inconsistent fiscal-year identities and
requires zero final settlement residual. It is not a general-ledger balance,
not a period close, and not a VAT reporting period calculator. The journal
admission remains same-month and domestic-only. Foreign fee posting and
cross-month persistence/corrections require separate reviewed storage changes.
No runtime write path or new confirmation control is enabled.

## Staging rollout for migrations 55–57

Use a new verified logical backup after all writers have stopped. The API
follows develop automatically; keep it in staging-only maintenance mode
before merge until the schema is verified. Keep payment writes and the taxi
income read pilot off. Inventory on the exact reviewed merge commit must show
applied=54, pending=3, exact_prefix=True, and historical merchant schema valid.
The pending list must be exactly TaxiJournalRegistration (20261213200000),
TaxiJournalReversal (20261213210000), TaxiJournalReplacement (20261213220000).

Use the one-shot command dotnet Taxora.Api.dll --staging-taxi-journal-migrate
with CashAccounting__AllowStagingTaxiJournalUpgrade=true and the exact staging
Railway environment ID. Older flags do not authorize this command. Require
TAXI_JOURNAL_STAGING_UPGRADE_COMPLETE applied=57 pending_after=0 new_taxi_history=0.
The final guard checks that the new tables and taxi registration kinds are empty;
no financial writes are expected. If any failure or partial upgrade occurs,
stop and inspect history; do not bypass the guard using the generic migrator.
Disable the opt-in, restore --migration-inventory and confirm 57/0, exact prefix.
Restore API normal operation only after schema and commit verification. Verify
health and the read-only accounting pilot inventory, plus authenticated portal
and journal when credentials are available. No automation or writer activation.
