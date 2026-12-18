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
 
## Next phases
1. Lossless workbook/CSV inspection and replayable generic reader recipes,
   including metadata preceding a table, multiple sheets and row range diagnostics.
2. General intake routes and document classification with structured extraction
   contracts; support additional formats only with validated decoders.
3. Bank, expense and income adapters; regression and blinded document tests.
4. Persistent admin conversations and privacy-safe, quality-reviewed feedback.
5. Controlled reintroduction of learned knowledge; compare against zero-shot
   baselines before enabling and keep deterministic integrity checks.
 
This is a first transport and analysis slice, not comprehensive support for all
file types or a replacement for the existing accounting engine.
