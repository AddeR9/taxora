# Clean Architecture – stegvis övergång

## Etapp 1: ren domängräns

- Taxora.Domain är ett separat .NET 10-bibliotek utan externa paket eller projektreferenser. Rena dokument-, utgifts-, finansierings-, leverantörs-, matchnings- och månadsregler samt intäktsfakta flyttas oförändrade från API:t. Befintliga namespaces behålls tillfälligt för att isolera strukturell förändring från beteendeförändring.
- Taxora.Api refererar till Domain. EF-entiteter, databas, HTTP, AI, parseradaptrar och orkestrering ligger kvar där tills deras gränser extraherats. Domänen får aldrig referera tillbaka till API, EF eller infrastruktur.
- Båda befintliga konsoltestprojekten refererar till verkliga produktionsprojekt i stället för att länka enskilda källfiler. ExpenseValidationChecks kontrollerar även att centrala regler körs från domänassemblyn och saknar API/EF-beroenden. Docker kopierar Domain före restore/publish; berörda CI-pathfilter inkluderar Domain.
- Ingen ändring av ekonomiska regler, UI, HTTP-kontrakt, databas, konteringsstatus eller betalningsperioder. Befintliga säkerhets- och revisionskontroller bevaras. Importerat underlag, AI-förslag, godkänd matchning och kontering är fortsatt separata bevis, inte en journal.

## Nästa etapper (separata PR)

1. Extrahera Application-use cases kring dokument och bank; endpoints ansvarar för HTTP/behörighetsgräns, use cases för orkestrering och transaktioner. Gemensam konteringsregel för preview och godkännande först efter regressionsanalys av befintliga skillnader.
2. Separera Infrastructure för EF, filstorage, AI och externa format. Behåll en monolit och databas; undvik generiska repositories och abstraktioner utan användningsfall.
3. Modellera verifierade betalningar, beloppsfördelningar och ekonomiska händelser med tydliga invariants, källspårning och tenant-isolering. Delbetalningar och samlingsbetalningar kräver ny modell, inte bara borttagna unika index.
4. Inför kontantmetoden som domänregel med bokföringsdatum, årsskiftesundantag, korrigeringar och skydd mot dubbelräkning. Ingen gissning utifrån fakturadatum eller AI. Verifiera branschregler och moms separat.
5. Gemensam rapportgrund för månadsöversikt, moms, SIE4 och NE; feature-baserad React-struktur och delade läsmodeller. Rensa äldre Åkarnet-kod först när beroenden och historik verifierats.

## Leverans

Varje etapp ska kunna granskas och testas separat. CI ska verifiera exakt PR-commit innan staging. Ingen automatisk merge, deployment eller datamigration i denna etapp.

## Etapp 2A: första Application-use case

- Taxora.Application refererar bara till Domain. MonthlyCostOverview äger validering av år, läsgräns, månadsgruppering och revisionsbundna resultat. Domänens befintliga MonthlyCostPolicy äger fortfarande alla beloppsregler.
- API behåller behörighetskontroll och HTTP-status; EfMonthlyCostSource implementerar ett avgränsat läsinterface med samma tenantfilter, sortering och maxgräns. Ingen ny journal eller ändrad beräkning.
- Typade resultat ersätter anonyma API-objekt för just detta flöde, med oförändrade JSON-fältnamn under befintliga webbstandarder. Testar use case med falsk datakälla och fast klocka, inklusive placering, revisioner, tomma månader och övergräns.
- Docker och CI omfattar Application. Ingen migration eller UI-ändring. Övriga endpoints och Infrastructure-projektet återstår.

## Etapp 2B/3A: banköversikt och första infrastrukturgräns

- BankCostOverview i Application äger sammanställning, sortering och typat resultat för befintlig bankkostnadsöversikt. EfBankCostSource behåller samma tre EF-frågor, senaste review-version, tenant- och dokumentrevisionsfilter. BankTransactionQueries delar befintlig tenant-avgränsning med övriga bankendpoints. Ingen ändring av ekonomiska belopp eller matchningsregler; de tre läsningarnas befintliga konsistensegenskaper ändras inte.
- Taxora.Infrastructure innehåller de oförändrade bank-CSV-, Excel-, PDF- och inkomsttextparseradaptrarna. Namespaces behålls tillfälligt. API refererar till Infrastructure, inte tvärtom. IncomeParserChecks refererar direkt till Infrastructure och Domain; intern Poppler-teståtkomst flyttas dit. Åkarnets egen Excel-läsare ligger kvar i API:t och behåller sina paket.
- Syntetiska tester verifierar sortering, tomma månader, belopp, scope, cancellation, JSON-kontrakt och assemblygränser. Docker och CI omfattar Infrastructure. Ingen migration, UI-ändring eller bokföringsmetod i denna etapp. EF och andra adaptrar flyttas senare.

## Etapp 3B: persistence och migrationshistorik

- TaxoraDb, samtliga befintliga EF-entiteter och alla migrationer inklusive snapshot ligger i Infrastructure/Persistence. Källfilerna flyttas byte för byte. Namespaces, migrations-ID:n, tabellmappningar, index, revisions- och tenantkontroller är oförändrade. EF hittar migrationsassemblyn via contextets assembly enligt standardkonventionen. Ingen ny migration, dataflytt eller ny databas.
- Infrastructure refererar till Application för IBankCostSource och implementerar EfBankCostSource samt gemensam banktransaktionsfråga. API registrerar adaptern som tidigare. Månatlig dokumentadapter ligger kvar i API eftersom den delar befintlig dokumentläsmodell; skrivflöden och övriga EF-frågor flyttas separat.
- EF CLI använder Infrastructure som target project och API som startup project. CI verifierar oförändrad snapshot, migrering av tom databas och uppgradering av syntetiska V4-data. Befintligt --migrate-only-flöde i API behålls. README uppdateras.
- Regressionstest kontrollerar att context, entiteter, samtliga 31 befintliga migrationer och snapshot ligger i samma Infrastructure-assembly, inklusive första och sista migrations-ID. Ingen anslutning till produktions- eller stagingdatabas i testet.
- Nästa steg: dela upp EF-konfigurationer per entitet/område efter gränsens verifiering; separera dokumentläsmodell, AI och skrivflöden stegvis. API behåller tills vidare direkta EF-paket eftersom kvarvarande endpoints fortfarande använder EF.

## Etapp 3C: separata EF-konfigurationer

- Varje befintlig EF-entitet har en egen fil under Persistence/Entities och en IEntityTypeConfiguration<T> under Persistence/Configurations. Alla 30 befintliga mappningsblock flyttas utan ändring av uttryck, ordning eller inställningar.
- TaxoraDb behåller DbSet-namn och registrerar konfigurationerna explicit i ursprunglig ordning. Explicit registrering väljs i stället för assembly-scanning för att undvika oavsiktliga konventions- och ordningseffekter. Entiteters namespaces, egenskaper och standardvärden är oförändrade.
- Regressionstest kontrollerar att samtliga mappade entiteter har exakt en konfiguration och att EF-modellen inte avviker från befintlig snapshot. Migrations-ID:n och historik kontrolleras fortsatt i CI, inklusive tom databas och syntetisk legacy-uppgradering. Ingen ny migration, schemaändring eller ändring av API/affärslogik.

## Etapp 4A: composition root

- Program.cs samordnar start, konfiguration, byggande av host, middleware, databasstart och endpoints. Composition innehåller separata klasser för DI, autentiseringsregistrering, rate limits, request pipeline, databasstart, underhållslägen och endpointregistrering. Auth/AuthenticationEndpoints äger befintliga auth-rutter.
- Befintliga tjänstelivslängder, registreringsordning, middlewareordning, cookie-/CSRF-inställningar, OTP-gränser, Google-verifiering, produktionskrav och underhållsspärrar bevaras. RuntimeSettings innehåller endast icke-hemliga uppgifter. Inga nya beroenden eller ändrade routes.
- Databasstartens befintliga stängning av övergivna Åkarnet-försök behålls (ingen ny automatisk migrering i produktion). Befintliga CI-smoke-, onboarding-, admin- och migrationskontroller ska verifiera extraktionen. Ingen UI-, databas- eller affärsregeländring.

## Etapp 4B: AI- och lagringsgränser

- Application äger IDocumentAnalyzer, IBankTransactionAnalyzer, IAccountingObjectStore och tillhörande analysresultat. Befintliga namespaces och JSON-attribut behålls för kompatibilitet. Domain är oberoende av leverantör och externa paket.
- Infrastructure implementerar OpenAI-dokumentanalys, bankklassificering och S3-lagring. Befintliga prompts, scheman, modellval, konfigurationsnycklar, gränser och svarskontroller bevaras. API:s workers och endpoints använder gränssnitt; arbetsflöden, åtkomstkontroller och lagringsnycklar förändras inte. Dokumentdatum avgörs av befintlig domänpolicy.
- Test med falsk HTTP-transport verifierar analysgränser, befintliga JSON-kontrakt och att lagring inte efterfrågas vid ogiltig konfiguration. Inga verkliga AI-anrop, uppladdningar eller kostnader i test. Email, webpush och äldre Åkarnet-adaptrar återstår. Ingen ekonomisk regel, schema- eller UI-ändring.
