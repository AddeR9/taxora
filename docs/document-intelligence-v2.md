# Document Intelligence V2 (phase 1)
 
## Direction
Keep the original document as the primary evidence. Use shared input transport,
document understanding and structured outputs, then validate locally before any
import or accounting decision. File type and document type are separate.
 
## Phase 1
- Shared Responses API input factory for PDF, supported images, XLS/XLSX, CSV/TSV, TXT and DOCX.
- Existing accounting analyzer uses the same transport. Its existing upload and analysis allowlist is unchanged.
- Opt-in bank admin zero-shot mode attaches the original CSV/XLS/XLSX even when
  the strict reader returns no candidates. It suppresses approved mappings,
  bank hints, current client mappings and prior conversation history.
- Local candidate mapping, replayability, currency/balance checks, human approval,
  and bank intake authorization remain unchanged. No automatic import or posting
  is added by the AI analysis. Zero-shot analysis can understand an original
  without being able to import it.
- `AccountingAI__DocumentIntelligenceEnabled=true` opts into direct original
  bank input. Default false. Do not enable with live customer data until the
  provider configuration, DPA, retention, residency, access, and cost handling
  have been reviewed. `store=false` alone does not guarantee zero retention.
- Provider spreadsheet views are bounded; exact row coverage is validated locally,
  never inferred from AI confidence.
 
## Phase 2 — generic tabular document source
- One bounded reader for workbook sheets and candidate CSV/TSV delimiters, with indexed rows, columns and accessible raw cells. No bank or template knowledge is needed for inspection.
- Zero-shot mode exposes source summaries and bounded `read_rows` windows from any decoded source, including rows beyond the provider's preview. Unknown column labels are visible in zero-shot mode; legacy mode stays masked.
- A single populated workbook sheet can be projected even if other sheets are empty, if its complete transaction table is structurally valid. Only wholly empty edge columns and a recognized metadata prefix may be removed.
- Workbook-wide limits are explicit. Multiple populated sheets and unknown prefixes are inspectable, but partial import is blocked. No arbitrary row deletion, merging across accounts, or execution of macros/formulas. Cached workbook values are read as provided.
- CSV replay, currency/balance checks, and existing approval boundaries remain unchanged. The source reader can read TSV, but the bank upload allowlist is still CSV/XLS/XLSX.

## Phase 3 — structured preliminary extraction
- Shared strict report contract: document type, ambiguity, issuer, dates, currency, totals, VAT, balances, and optional source coordinates. Field-specific checks reject malformed values, duplicates, impossible locations and mismatched decoded cells.
- Zero-shot agent uses `report_document` and `test_interpretation` in the same request-local loop. No second paid classification request is required for bank analysis. An AI bank proposal requires an unambiguous bank-statement classification and successful full local projection. Transaction count and period come from the deterministic projector, not generated text.
- Admin analysis renders structured preliminary facts and distinguishes local cell matches from model-only readings. Cell matches establish presence, not factual semantics or accounting authority. The model cannot select or approve a bank template in zero-shot mode; opening a case no longer suppresses zero-shot just because a prior template exists.
- Generic standalone `DocumentIntelligenceAnalyzer` uses the common direct input factory and strict Responses schema. Its PDF/image/page facts remain model-reported; it is available for future intake adapters, not yet routed to the customer upload flow. Existing detailed receipt/invoice extraction and posting policies are unchanged.
- AI output never imports by itself; approval and local projection safeguards remain. No customer data used in tests.

## Phase 4 — admin blind-testing and correction
- A protected continuation contains at most the last three exchanges and prior
  validated candidate. It is authenticated, encrypted, bound to the admin,
  case and revision, and expires after 30 minutes. The browser only retains
  it in memory. Restarting a case or choosing a new blind analysis clears it.
  The original is reattached and every financial validation is repeated.
- `AccountingAI__DocumentIntelligenceBlindTestEnabled=true` (default false)
  pauses automatic approved-template imports, replay, format revisions,
  learning and resolution in the bank intake flow. This is a deliberate
  analysis-only staging mode; enable both document intelligence switches,
  alongside existing bank intake and AI settings. It does not erase any
  historical templates, imported transactions or knowledge. Leave the blind
  switch off for normal intake. Use new, not previously resolved originals.
- A disposable admin-only document test accepts the direct input formats (PDF,
  JPG/JPEG, PNG, WebP, XLS/XLSX, CSV/TSV, TXT, DOCX) up to 5 MiB, checks file
  envelopes, and returns a preliminary structured report. No original, result,
  template, or accounting entry is saved by Taxora; provider data handling
  remains a separate consideration. It is not a bank or expense import route.
- The admin UI shows preliminary extraction, local validation and an explicit
  fresh analysis action; it does not claim that a conversation is proof.
- Synthetic tests verify continuation scope, expiry, bounded history and
  repeated local validation with scripted model responses. The real unknown
  document quality benchmark must use independent unseen examples on staging.

## Next phases
1. Coverage-aware replayable recipes for more complex multi-table and multi-sheet documents; explicit metadata/transaction classification and account separation.
2. General intake routes and document adapters for additional formats; integrate the standalone report service with expense and income intake without redundant provider calls.
3. Durable conversations if needed and privacy-safe quality-reviewed feedback.
4. Blinded document tests and controlled reintroduction of learned knowledge; compare against zero-shot baselines before enabling and keep deterministic integrity checks.

This is a transport, tabular and structured-analysis slice, not comprehensive support for all file types or a replacement for the existing accounting engine.

## Phase 5 — original-first AI intake, independent of legacy table layouts

When document intelligence is enabled, opening or analyzing a bank intake case
does not run the old strict table candidate reader, and no new original is
automatically imported or replayed from the template registry. The original is
attached and the AI can create a source-coordinate plan. Such a plan can classify
arbitrary preambles, headers, metadata and summaries and can declare transaction
ranges across multiple populated worksheets, with one common mapping. The generic
decoder supplies raw cells; no fixed header, rectangular rows, or single-sheet
requirement precedes analysis.

The plan covers every populated row in the chosen delimiter view or across all
populated workbook sheets; overlapping or unclassified ranges and excluded
transaction-shaped rows are rejected by deterministic validation. The AI reads
the original even if the decoder or financial projection cannot validate it.
The admin sees the preliminary classification separately from the bank import
proposal, and reviews the proposed row ranges against the original. Preview and
resolution rebuild the exact plan from original bytes and validate amounts,
dates, evidence, account, duplicate/overlap and case revision. No AI result
writes transactions.

Plans are single-original audit records, not automatically reusable global
format templates. The existing immutable audit registry stores the non-content
mapping on reviewed resolution; existing database size limits still apply.
Multiple accounts or differing column mappings across worksheets require further
review rather than combining them automatically. PDF/image/other document
analysis remains available in standalone admin testing, not as a bank import
route. The existing legacy reader remains for the old, explicitly selected
non-document-intelligence path.
