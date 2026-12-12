# Frontend-arkitektur – feature-baserad struktur

## Bakgrund

`src/` bestod tidigare av ~75 platta filer (TSX/TS/CSS) direkt i `src/`, utan
mappstruktur. Flera filer importerades brett över hela appen (t.ex.
`AccountingDocuments.tsx`, `costSummary.ts`, `connectionApi.ts`), medan
kund- och byråportalen redan var tydligt åtskilda i praktiken. Den här
omstruktureringen flyttar filer till feature-mappar utan att ändra
beteende, HTTP-kontrakt, CSS-klassnamn eller affärslogik.

## Struktur

```text
src/
  app/                 Routingskal (App.tsx), entrypoint (main.tsx), globala styles.css
  features/
    auth/              Inloggningsdialog, authApi
    onboarding/         Kontoprofil/onboarding, accountHubApi
    connections/        Leverantörskoppling (connectionApi, SyncProgress) – delas av kund- och byråportal
    documents/           Delad dokumentkärna: typer/helpers (documents-core.ts), dokument-UI, kort för
                        kostnad/faktura/leasing/lån/betalning, costSummary, documentAssessmentView
    loans-vehicles/      Lån- och fordonsregister
    bank/                Bankimport och kostnadsvy
    customer-portal/     Taxiföretagarens portal (Portal.tsx, MonthlyReports.tsx)
    agency-portal/       Redovisningsbyråns portal och granskningskö
    admin/               Adminportal och ärendegranskning
    push/                Web push / PWA-installation
    akarnet-login/       Åkarnet molninloggning
    ledger-demo/         Fristående huvudbok-/stagingdemo (prototyp, ej kopplad till produktionsflödet)
  shared/
    ui/                  Generiska presentations­komponenter (ikoner, rapportmeny) och delad CSS
    assets/              Bilder
```

## Varför `documents/` och `connections/` är delad kärna

`AgencyDocuments.tsx` (byråportal) och `BankWorkspace.tsx` (bank) använder
`DraftDocument`, `DocumentKind`, `kindLabels` och `monthLabel` som
definierades i `AccountingDocuments.tsx`. Om dokumentfunktionen hade flyttats
in under `customer-portal/` hade `agency-portal/` och `bank/` behövt bero på
`customer-portal/`, vilket är fel beroenderiktning (byrå- och bankvyer ska
inte bero på kundportalens UI). Därför ligger **typerna och de rena
helper-funktionerna** i en egen fil, `features/documents/documents-core.ts`,
separerad från UI-komponenterna i `AccountingDocuments.tsx`. UI-komponenterna
(`DocumentUpload`, `MonthlyDocuments`) används bara av `customer-portal/` men
ligger ändå i `documents/`, eftersom de delar modul med `documents-core.ts`
och övriga dokumentkort. `AccountingDocuments.tsx` re-exporterar
`documents-core`-symbolerna så att alla befintliga importer fortsätter
fungera oförändrat.

Samma resonemang gäller `connectionApi.ts` (rapport-/notis-typer som används
av både kund- och byråportalen) – den ligger i en egen `features/connections/`
i stället för att tillhöra någon enskild portal.

## `@/`-alias

`tsconfig.json` (`baseUrl`/`paths`) och `vite.config.ts` (`resolve.alias`)
definierar `@/*` → `src/*`. Alla importer inom `src/` skrivs som
`@/features/...`, `@/shared/...` eller `@/app/...` i stället för relativa
`../../`-kedjor. `tests/*.test.mjs` körs direkt med Node och har inget
bundlerbaserat alias, så de använder fortsatt relativa sökvägar
(`../src/features/.../fil.ts`).

## Vad som INTE ändrades

- Ingen ändring av affärslogik, bokföringsregler, HTTP-kontrakt, CSS-klassnamn
  eller komponentbeteende. Flytten är en ren fil- och importomstrukturering.
- `index.html` pekar nu på `/src/app/main.tsx`; `.github/workflows/pwa-checks.yml`
  är uppdaterad med samma sökväg i sin path-filter.
- Övriga CI-workflows som filtrerar på `src/**` påverkas inte eftersom alla
  flyttade filer fortfarande ligger under `src/`.

## Nästa steg (separata PR, ej del av denna flytt)

1. Dela upp de största container-komponenterna (`MonthlyReports.tsx`,
   `AgencyDocuments.tsx`, `AgencyPortal.tsx`) i mindre underkomponenter nu när
   de har ett tydligt feature-hem.
2. Utvärdera om `ledger-demo/` (frikopplad prototyp) ska tas bort eller
   formaliseras som en riktig huvudboksvy, i linje med etapp 5 i
   `clean-architecture.md`.
3. Överväg barrel-exports (`index.ts`) per feature om importlistorna växer,
   men undvik det tills ett verkligt behov finns (fler barrels ger fler
   cirkularitetsrisker).
