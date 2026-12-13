# Taxi income accounting — first boundary

This phase introduces a pure domain normalization policy for existing Åkarnet
and Uber/Bolt monthly reports. It does not modify any existing read/write path,
journal registration, payment data, or migrations. The existing parser outputs
remain the original source facts.

## Source adapters and identity

- Åkarnet: MonthlyReport.Id, SourceDocument.Id and OrganizationId, the selected
  month, and the existing AkarnetSummary paid gross/net/VAT and BOM. The source
  reader must verify tenant scope, checksum, selected period and latest revision
  before normalization. Shift month is not a payment date. A rounding difference
  between gross and net + VAT is unresolved, not silently repaired.
- Uber/Bolt: AccountingDocument.Id, exact Revision and OrganizationId, with the
  existing IncomeStatement from the supported parser. A subsequent adapter must
  verify the document, provider, parser provenance, status and current revision.
- Normalization preserves nullable components, explicit zeros, source-reported
  totals and the original source/version. It does not calculate net payout or
  assume the inclusion/tax treatment of tips, incentives, fees or BOM. Negative
  adjustments and other currencies are outside this first nonnegative SEK scope.

A normalized report is not payment evidence, proof of month completeness,
evidence of distinct sales, a VAT decision or authorization to post.

## Subsequent slices

1. Read-only application adapter using authorized current source revisions;
   retain original reports when a structural validation exception occurs.
2. Establish coverage and overlap across providers before aggregation; protect
   against duplicates, reuploads, stale revisions and already recognized events.
3. Establish actual payment/collection and clearing evidence under the cash
   method, including year-end and any intermediary collection arrangements.
   Never substitute report month end or bank payout date indiscriminately.
4. Resolve separate revenue, output VAT and platform fee/fee VAT treatments
   (including foreign/reverse-charge cases), and reconcile actual payouts.
5. Produce preliminary balanced proposals for eligible cases, then integrate
   with journal admission and proper corrections under an explicit rollout gate.

Keep exceptions visible without mandatory per-report confirmation. The
existing definitive writer remains disabled; no UI changes in this slice.
