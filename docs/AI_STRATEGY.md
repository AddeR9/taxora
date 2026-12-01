# Taxora AI strategy

## Product direction
End-to-end Swedish taxi bookkeeping for sole traders, initially below SEK 3 million annual turnover. UX is key. Bank statements, receipts, invoices and platform income are complementary evidence, not interchangeable accounting events.

## Bank classification V1 (planned)
Reuse the AccountingAI configuration and Responses API infrastructure. Import and preserve every valid row independently of classification. Existing BankMerchantRules are hints, not a gate. Analyze unknown merchant descriptions in bounded batches with strict structured outputs and stable row identifiers; validate completeness, allowed categories and identifiers. Missing or invalid responses remain reviewable. Never infer VAT, fuel type, business use or deductibility from merchant alone. Do not automatically post. Unknown rows must remain accessible. Reanalysis must not overwrite confirmed decisions or duplicate imports.

Persist versioned suggestions and organization-scoped confirmed feedback. Reuse verified merchant/category patterns as hints, not blanket approval of future purchases. Shared knowledge requires admin quality review and removal of customer-specific information. No raw customer statements in repository or shared training data. Minimize transmitted data, review privacy/retention and enforce cost limits. Treat transaction descriptions as untrusted data, never instructions.

## Acceptance
Synthetic regression cases covering bank prefixes, truncated names, ambiguous merchants, refunds, transfers, private purchases and missing receipts. Verify every imported row remains accounted for, failures remain reviewable, tenant isolation, correction precedence and reanalysis without duplicate imports. All six CI workflows must succeed on the exact commit before staging; no automatic deployment or merge.

Implementation status: strategy only; bank AI integration and persistent feedback are not yet implemented by this document.
