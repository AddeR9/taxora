# Bankimport och transaktionskontroll – beslutad målbild 2026-11-30

## Företagsportal
1. Bifoga underlag (befintlig drag-and-drop och kamera; utöka med säker, separat bankimport).
2. Kontrollera transaktioner / Lägg till kostnad (riktiga knappar, mobil först). Kontroll kan öppnas när importer finns. Manuell kostnad fungerar även utan bankimport.
3. Befintlig månadsöversikt längst ner. Det redundanta Rapporter-kortet tas bort, inte rapportdata.
Behåll godkänd färg, logotyp, månadsstruktur och befintliga finansieringsflöden.

## Funktionella krav
- Import bankoberoende: källformat, kontoidentitet, valuta, bokföringsdatum, belopp med tecken, originaltext, stabil identitet, kontrollsummor samt importhistorik. Format väljs efter anonymiserade bankexempel. Ingen rå bankdata skickas till AI som standard.
- Spara transaktioner organisationsisolerat och idempotent. Skilj identiska legitima köp från omimport; ofullständiga/otydliga perioder och konflikter kräver kontroll. Ingen tyst kassering.
- Matcha befintliga underlag/kostnader innan nya föreslås; använd tidigare uttryckligen bekräftade val som förslag, därefter handlarregler. Okända rader granskas. Kontering eller momsavdrag får inte grundas enbart på handlarträff.
- Taxiutgifter prioriteras: drivmedel, laddning, däck, biltvätt, parkering, service, avgifter, försäkring, finansiering, telefoni. Bränslehandlare är tvetydiga. Sannolikt privata köp grupperas men förblir synliga och ändringsbara; massbekräftelse är uttrycklig. Blandade köp kan fördelas.
- Inbetalningar, återbetalningar, egna överföringar och plattformsavräkningar hanteras separat. Privata köp från företagskonto kan utgöra egna uttag, privat betalda företagskostnader egna insättningar.
- Manuell kostnad: datum, handlare, belopp/valuta, kategori, betalsätt/konto, möjlighet att bifoga underlag och dokumentera affärshändelsen. Samma kostnads- och granskningsflöde som import; undvik dubbelbokföring. Underlags- och momsvalidering separat, före definitiv bokföring.
- Admin kan senare förvalta versionshanterade handlarregler. Företagarnas individuella val delas inte mellan organisationer.
- Inga skenbara sparfunktioner, bokningar eller importknappar innan backend, behörighet, verifiering och tester finns.

## Leveransordning
A: Ta bort redundant rapportkort; döp uppladdning till steg 1; konservativ regelmotor med regressionstester (ej ansluten till portal ännu).
B: Serverbaserad bankimport, datamodell, dubblettskydd, organisationskontroll, tester med anonymiserade exempel.
C: Kontrollsida och manuella kostnader, riktiga persistenta API:er, placera steg 2 mellan uppladdning och månadsöversikt.
D: Underlagsmatchning, bankavstämning, kontering och adminregler; särskilda kontroller för moms och finansiering.

## Fas B – första adapter och lagring
- Normaliserad CSV v1: exakt rubrik `date;description;amount`, ISO-datum, signerade SEK-belopp med punkt eller komma, citattecken för semikolon i text. Inga bankunika format antas ännu. Max 5 000 rader, 1 000 000 tecken, period högst 366 dagar. API tar CSV som text i JSON och kräver uttrycklig bekräftelse av konto och period.
- Konto registreras en gång med användarvald etikett (inte fullständigt kontonummer) och typ business/private/mixed. Konto-ID måste återanvändas för samma konto; ingen verifiering av bankidentitet. Originaltext bevaras i organisationsägd import, inte skickad till AI eller byrå. Åtkomst via ägar-/adminmedlemskap och CSRF för skrivning.
- Exakt normaliserad radmultimängd och bekräftad period ger idempotens även när filrader sorteras om. Identiska köp i samma fil bevaras. En överlappande period med annat innehåll avvisas helt tills en särskild konfliktlösning byggs; ingen automatisk sammanslagning. Serialiserbar transaktion skyddar samtidiga importer. Ingen bokföring, momsberäkning eller verifierad saldoavstämning ännu.
- Import-API och testspecifikation finns, men exponeras inte i portalen innan bankformat och UI integrerats. EF-snapshot anpassad efter befintligt mönster; CI måste verifiera den och migration på ren/äldre databas innan staging.

## Fas C – preliminär kontroll och manuella kostnadsutkast
- Faktiska portalåtgärder och persistenta API:er. Kontroller sparas som versionshistorik, även ändring/återställning; massbekräftelse begränsad till 500 granskade rader. Ingen automatisk klassificering blir bokföring. Inbetalningar och överföringar hålls separat.
- Manuell kostnad lagras som utkast, med valfritt befintligt dokument. Utkasten visas separat och inkluderas inte i bokförda månadssummor innan säker underlagsmatchning byggts. Inga momsavdrag eller ledger writes. Direkt filuppladdning sker i steg 1.
- Import via separat kontoutdragsdialog som öppnas från steg 1, standardiserad CSV. Native bankadapter, samlad filrouter, manuell utkaständring och matchning återstår. UI och EF verifieras i CI före staging.

## Native bank format foundation
Skandia v1 is the first approved layout, based on the observed export structure only.
ExcelDataReader reads XLS/XLSX with bounded input, exact header and period metadata.
Signed amounts, dates, consecutive balances, row order and existing canonical CSV
fingerprint are validated before persistence. Original workbook bytes and template ID
are retained separately; the original is downloadable by the owning organization.
General upload routes recognised bank spreadsheets to account confirmation; unknown
bank formats fail safely rather than being accepted as Åkarnet. CSV remains supported.
No customer file or transaction values are included in Git. Synthetic tests only.
Next increment: privacy-filtered schema-only AI proposal, versioned database template
registry and explicit admin approval; no unknown layout is automatically trusted.

## Cost-first review (no accounting by filtering)
Known taxi merchants become expandable category suggestions. Known restaurant, grocery,
entertainment and clothing merchant aliases are hidden in a separate searchable group.
Unknown debits and credits are also separate, not individually demanded by the default
cost view. All original rows remain accessible; a hidden row can be confirmed as a
business/mixed expense directly, using the existing immutable review history. No
automatic private decision, VAT, ledger entry, AI call or assertion of bank reconciliation.
For company and mixed accounts all flows still need separate reconciliation. No manual
draft matching or automated merchant industry discovery in this increment.

## Unified upload
Validated Skandia workbooks identify an account from the explicit account field, not file name or masked suffix. Organization-scoped identity and unique index prevent a second account for known identities. Only the masked suffix is returned to the browser; legacy accounts require explicit selection/binding, verified against previously retained native originals. Known accounts import directly. New accounts ask for type inline, CSV without metadata asks for account and full period. Unconfirmed files remain in memory until confirmed; no modal or duplicate file picker. Unknown formats still fail closed. No accounting decisions are inferred from the upload.

## Monthly cost workspace
The inline cost workspace groups eligible debits across imported accounts by booking month. Known fuel merchants are proposals under Drivmedel, not proof of fuel type or VAT. One atomic month-scoped review confirms all current proposals; optimistic versions prevent overwriting concurrent decisions. Removal saves a private decision, original evidence remains, and undo is version-checked. Excluded/unknown payments are not listed unless the user searches in Add cost. Financing payments are not bulk-proposed. Bank-confirmed payments update the monthly overview separately from document outlays; do not sum them until receipt/invoice reconciliation has been implemented. Manual drafts remain separate and unposted. No migration or ledger posting is introduced.

## Receipt and invoice match suggestions (read-only)
The month cost endpoint proposes evidence only for exact gross SEK amount, matching normalized merchant, and booking/document dates within three days. A candidate must be unique in both directions. All owned negative bank rows in the adjacent date window participate, including excluded/private payments, to avoid assigning one original to multiple payments. Only non-excluded sorted receipt/invoice metadata is considered; no AI request. If the bounded candidate set is too large, no unique match is asserted. The UI shows possible matching evidence and a download link, or an ambiguous status, and refreshes when documents change. No persistent link, automatic accounting, VAT inference, combined total or invoice payment allocation yet. Invoices paid more than three days after issue need a separate reconciliation flow.

## Confirmed reconciliation links
Explicit single or bulk confirmation records an immutable transaction/document revision pair and user/time. A filtered unique index permits one active link per transaction and document. Release records actor/time rather than deleting history. Candidate uniqueness is rechecked server-side in a serializable transaction; stale reviews, changed documents or reserved evidence are rejected. A changed review or document revision makes the link stale; release it before confirming again. Monthly overview displays valid linked bank payments separately from unlinked payments, and never adds linked amounts to document costs. The latter remains a provisional document-based expense total, not a complete combined ledger; unmatched payments and manual drafts need further accounting verification. Long-delay invoices and split-payment reconciliation remain out of scope.

## Accounting Core: invoice due-date proposals
The same version-checked reconciliation link flow now supports a second date anchor: the current invoice's proposed due date, provided the hint is done, its issue date agrees with stored metadata, and the due date is at most 120 days after issue. The existing +/-3 day tolerance, exact gross SEK amount, merchant identity and mutual uniqueness still apply. The expanded bounded document/payment queries include competing payments across months; overflow disables suggestions. Due-only matches require individual confirmation and are not included in bulk linking. Existing separate document and payment totals are unchanged. This supersedes the earlier issue-date-only limitation for these narrowly scoped cases; very late payments and installments remain out of scope.

## Exception-driven intake and feedback
The first UI increment uses actual upload and analysis states, distinguishes
received files from processing and remaining account choice, and never claims
that a saved file has been definitively booked. No artificial progress timer.
Target: preserve supported but unrecognized originals in tenant-scoped
intake storage before creating a durable support case. Customer sees a calm
received/under review status and no technical parser labels. Exclude unresolved
items from cost/income projections. Admin verifies source type, format, data,
scope and account identity; publish only through ordinary validated import.
An unknown source may be an expense, income, bank statement or private item.
Global template knowledge contains only validated structural mapping rules and
synthetic fixtures; customer originals and account binding remain tenant-scoped.
Version, preview, approval, rollback, access/audit and idempotent retry required.
Infer observed transaction span, not full statement coverage. Keep account choice
when no trustworthy account identity exists. Until durable intake and review exist,
do not hide rejected uploads or imply support received an unsaved file.
This UI increment does not implement that persistence/admin workflow.

### Bank intake pilot (PR 112)

The next implementation supersedes the memory-only fallback for unknown supported bank files when BankIntake:Enabled and the admin preview are enabled. Migration 58 creates an immutable organization-owned intake case with original bytes, versioned structural mappings, version-bound account bindings and completion push outbox. The customer can withdraw pending cases; original and audit history remain. Review requires an existing verified account and current MFA admin. The date interval is inferred from validated transaction dates, not proof of full statement coverage. Admin reviews all rows, signs and currency before publication. Publication writes the normal bank batch, review job, case resolution and completion inbox/outbox in one serializable transaction; it never creates journal entries. Exact same-account duplicate batches are reused; conflicting overlap remains pending. Only explicitly verified bank/full-account/SEK columns in CSV support unattended repeat import with the latest approved mapping. No bank or account inference from file names or suffixes. The registry shares schema, never transaction rows or customer account bindings. AI suggestions are opt-in via AccountingAI:BankFormatEnabled and admin action; only allowlisted column labels go to the model. Real unsupported formats, separate debit/credit, multi-sheet layouts and missing account evidence still need manual work or adapters. Ordinary document failures use the existing protected correction workflow. In-app completion is durable; device push is attempted at most once when enabled and subscribed. No delivery claim on transport failure.

Staging rollout: keep feature disabled, verify backup and quiescence, inventory exact 57 applied and only migration 20261214150000_BankFormatIntake pending, run --staging-bank-intake-migrate with BankIntake:AllowStagingUpgrade=true, verify 58/0, restore read-only maintenance command and remove upgrade flag. Enable BankIntake:Enabled only after deployment and authenticated pilot validation. Existing reset script predates migration 58 and must not be used unchanged. Synthetic fixtures are not real bank-export verification.
