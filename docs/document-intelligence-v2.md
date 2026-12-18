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

## Next phases
1. Coverage-aware replayable recipes for more complex multi-table and multi-sheet documents; explicit metadata/transaction classification and account separation.
2. General intake routes and document adapters for additional formats; integrate the standalone report service with expense and income intake without redundant provider calls.
3. Persistent admin conversations, controlled corrections and privacy-safe quality-reviewed feedback.
4. Blinded document tests and controlled reintroduction of learned knowledge; compare against zero-shot baselines before enabling and keep deterministic integrity checks.

This is a transport, tabular and structured-analysis slice, not comprehensive support for all file types or a replacement for the existing accounting engine.
