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

## Etapp 4B: externa integrationer

- Application äger kontrakt för dokumentanalys, bankklassificering, dokumentlagring och e-post. Befintliga JSON-fält och namespaces behålls. AI-resultat är fortfarande förslag/fakta, inte bokföringsbeslut.
- Infrastructure implementerar AI-klienter, S3, Resend, byråinbjudningar och historisk rapporttransport. AWS-paketet flyttas dit. Byråinbjudningar använder IHostEnvironment i stället för ett webbspecifikt beroende. DevelopmentEmailSender ligger kvar i API:t och registreras endast enligt befintlig utvecklingsspärr.
- API injicerar Application-kontrakt för AI, fillagring och e-post. Dokumentdatum avgörs genom befintlig ren DocumentDatePolicy. AI-prompter, modellinställningar, request-/responseformat, timeout, store=false, leverantörsval och behörighetsregler ändras inte. BankAiPrivacy och bakgrundsjobb är kvar i API tills orkestrering extraheras. Historiska Åkarnet-klienter flyttas eller avvecklas separat.
- Regressionstest använder syntetisk HTTP-handler (inga riktiga API-anrop) och kontrollerar assemblygränser, AI-resultat och store=false. Ingen ändring av schema, bokföringsregler eller UI.

## Etapp 5A: gemensamt skrivflöde för bankgranskning

- SaveBankReviews i Application återanvänder BankReviewRules i Domain för båda befintliga review-endpoints (batch respektive månad). Validerar bekräftelse, storleksgränser, dubbletter, revisioner och belopp innan någon skrivning påbörjas. Typade resultat mappas till befintliga HTTP-statusar och felkoder.
- EfBankReviewStore i Infrastructure hämtar enbart tenant-avgränsade transaktioner inom vald batch eller månad, läser senaste version och sparar append-only-beslut atomärt med samma unika index och konfliktkoder. Vid konflikt kopplas osparade entiteter loss från context. Månadsvyn inkluderar fortsatt endast utgående transaktioner; batchvyn kan hantera intäktsavräkningar.
- HTTP-lagret behåller Owner, CSRF, månadsvalidering, no-store, rate limits och befintligt request-/responseformat. Ingen ny migration, matchningsmodell eller bokföringsregel. Testar use case med falsk store, inklusive fel i andra raden utan delvis skrivning, revisionskonflikter, tenant/actor/scope, gränser och belopp. EF-integration verifieras fortsatt i CI och staging.

## Etapp 5B: bankavstämning

- ConfirmBankDocumentLinks och ReleaseBankDocumentLink i Application validerar bekräftelse, unika ID:n, revisioner, granskningsbeslut och krav på individuell fakturamatchning. EfBankReconciliationStore äger tenant-avgränsning, reservationer, seriell transaktion och append/release. Ren valideringscallback körs mot evidens inuti samma transaktion, innan några länkar läggs till.
- EfBankMatchSource återanvänder exakt befintligt kandidatfilter, gränser och BankDocumentMatching för både läsvy och bekräftelse. DocumentAssessment och det oförändrade persistenta PostingHint-kontraktet flyttas till Infrastructure, utan ändrade JSON-fält eller namespaces.
- HTTP-rutter, felkoder, CSRF, rate limits och historiska länkar bevaras. En-till-en-regeln ändras inte; delbetalningar kräver separat domänmodell. Fake-store-regressioner verifierar revisionskonflikter, privata/ambigua transaktioner, ofullständigt kandidatunderlag, individuell bekräftelse, scope och frikoppling. Faktisk databasverifiering återstår.

## Etapp 5C: gemensam konteringspolicy

- ExpensePostingPolicy i Domain samlar kontoval, momsgränser, debet/kredit och balanskontroll för ordinära kostnadsförslag. Företagarens ExpensePostingPreview och byråns godkännande använder samma radberäkning. Förhandsgranskning behåller fyra betalningskonton, byrån två; källvalidering, individuella bekräftelser, leasinggrindar, behörighet, revision och JSON-format ändras inte.
- Ingen bokföring, periodändring eller ny skatteregel. Regressioner jämför exakta rader för samtliga befintliga konton, noll/partiell/full moms, spärrade konton/belopp och bekräftelser. Ekonomiska förslag är inte bokförda verifikationer.

- CI: den tidigare automatiska Åkarnet Cloud Worker Checks ersätts i samma workflow-fil och jobb-ID av Taxora API runtime checks. Behåller explicit produktionsmigration, Railway HTTPS/CSRF-smoke, frontendbygge och produktions-Dockerbygge. Avvecklar gamla browser-/worker-/Semel-kontroller från CI; historisk integrationskod och Dockerfile lämnas orörda. Branch protection måste verifieras separat före merge eftersom checknamnet ändras.

## Etapp 5D: dokumentens konterings-use cases

- PreviewExpensePosting och PreviewLoanPosting i Application återanvänder Domain-regler; EfDocumentPostingPreviewSource avgränsar dokumentläsningen till organisation, originalets status och befintliga specialgrindar. Låneförhandsgranskning använder TimeProvider för svensk kalenderdag. Ingen bokföring eller ny periodregel.
- ApproveExpensePosting i Application behåller valideringsordningen och konteringspolicyn. EfExpenseApprovalStore gör den revisions- och behörighetsvillkorade uppdateringen med samma query vid läsning och skrivning. AgencyDocumentQueries delas med övriga byråendpoints. Befintligt godkännandeförslag i JSON har samma fält och radordning; ingen ledger-skrivning.
- DocumentReadModel och EfMonthlyCostSource flyttas till Infrastructure, med befintliga namespaces och oförändrade beräkningar. HTTP-lagret behåller CSRF, autentisering, no-store, rate limits, routes och status/felkoder. Regressioner med falska adapters testar källgrindar, revision, konto/moms, leasing, behörighet, villkorad skrivning och JSON-kompatibilitet.

## Etapp 6A: betalningsdomänen (isolerad modell)

- `Taxora.Domain.Payments`: SekAmount (positivt exakt SEK-belopp, precision 18,2), Payment (uttryckligen etablerat betalningsbevis med eget ID, käll-ID, organisation, riktning, datum), SettlementDocument (verifierad dokumentrevision och bruttobelopp), PaymentAllocation (bekräftad beloppsfördelning med oföränderlig historik) och PaymentAllocationPolicy.
- Fördelning är många-till-många: flera betalningar kan reglera ett dokument och en betalning kan fördelas över flera dokument. Policyn kontrollerar båda återstående beloppen, organisation, riktning, dokumentrevision, unika ID:n och bekräftelseaktör. Frikoppling behåller historiken. Aktiva fördelningar mot gammal dokumentrevision kräver ny granskning.
- Fördelat bruttobelopp är inte företagskostnad, avdragsgill moms eller bokförd verifikation. Betalningsdatum måste etableras separat från dokumentdatum, förfallodatum och kontoutdragets bokningsdatum; modellen härleder inte något av dessa datum eller någon bokföringsperiod.
- Detta är en ren domänmodell med regressioner, ännu inte inkopplad i befintliga endpoints eller EF. Kontraktet kräver komplett och konsistent snapshot av berörda fördelningar (även historik); kommande persistens måste säkerställa källdeduplicering, atomär samtidighetskontroll, behörighet, återläsning och revisionsgranskning. Befintliga BankDocumentLink-index och data ändras inte. Refunds, kvittningar, nettoutbetalningar, valutaväxling, kontantmetodens periodisering och årsskiftesregler behandlas separat.

## Etapp 6B: affärshändelse och konteringsförslag (isolerad modell)

- `Taxora.Domain.Accounting.AccountingEvent` skapas endast från en aktiv bekräftad betalningsfördelning för rätt betalning, organisation, riktning och dokumentrevision. Händelsens bruttobelopp är det fördelade beloppet, inte hela fakturan. Käll-ID, betalningsdatum och bekräftelsehistorik bevaras i en oföränderlig snapshot.
- PostingLine har ett positivt exakt SEK-belopp på en sida (debet eller kredit) och fyrsiffrig kontokod. Syntaxkontroll är inte kontroll mot en kontoplan. Posting kräver uttryckligt konteringsdatum, regelversion och minst två rader. Summorna ska balansera och motsvara hela händelsens fördelade bruttobelopp i detta avgränsade settlement-fall; rader kopieras till en skrivskyddad samling.
- ConfirmedPosting är ett bekräftat konteringsförslag med aktör och tidpunkt, inte bokförd verifikation. Betalningsdatum, konteringsdatum och bekräftelsetidpunkt hålls isär. Ingen kontoplan, momsbedömning, kontantmetod, periodregel, automatisk kontering eller bokföring aktiveras.
- Tester täcker källspårbarhet, delbetalningar, ogiltiga/föråldrade källor, organisation, beloppsprecision, kontoformat, balans, fullständig representation av fördelat belopp, oföränderliga rader och bekräftelse. Befintliga produktionsflöden påverkas inte. Före integrering krävs källdeduplicering, atomär engångsregistrering, behörighet, återläsning, revisions-/frikopplingskontroll och rättelser. FiscalPeriod och recognition-policy avgör senare giltig period och konteringsdatum; sammansatta händelser, årsskifte, återbetalning och kvittning kräver egna regler.

## Etapp 6C: räkenskapsår och arbetsperioder (isolerad modell)

- FiscalYear beskriver ett organisationsbundet kalenderår. FiscalPeriod beskriver en kalendermånad i året med inkluderande start/slut och egen revision. Intervall är kontinuerliga utan överlapp, även vid skottår och årsskifte. Förkortade/förlängda eller brutna räkenskapsår ingår inte i första modellen.
- PeriodPostingPolicy kontrollerar ett konteringsförslags uttryckliga AccountingDate mot aktuell arbetsperiod och organisation. Inaktuell revision, datum utanför perioden och låst period avvisas. Den härleder aldrig bokföringsdatum från betalningsdatum eller dokumentmånad, flyttar aldrig en händelse till nästa öppna period och är inte en momsperiodregel.
- Lock skapar en ny oföränderlig snapshot med ny revision, aktör och tidpunkt. Ingen upplåsning eller formell årsavslutning implementeras. Persistens/use case måste senare läsa aktuell period, säkerställa unika år/månader, auktorisera och kontrollera stängningsberedskap samt atomärt samordna låsning med registrering av konteringar. En gammal snapshot kan inte skydda mot samtidighet.
- Domänregressioner täcker datumgränser, skottår, alla tolv månader, årsskifte, organisation, revision, låsning och oföränderlig historik. Befintliga endpoints, databaser och månadsöversikter kopplas inte till modellen i detta steg. Kontantmetodens regler, årsskifte, korrigering, deklaration och momsperioder behandlas separat.

## Etapp 7A: betalningspersistens – schema och lagringsmodeller

- Separata EF-lagringsmodeller och additiv migration för Payments, SettlementDocuments och PaymentAllocations. Exakta positiva SEK-belopp kontrolleras även i databasen; numeric utan implicit avrundning. Betalningsbevis är unikt inom organisation, inte globalt. Sammansatta främmande nycklar förhindrar att fördelningar kopplar betalning och dokumentrevision från olika organisationer eller olika riktningar. Bekräftelse/frikoppling har separata aktörer och tidpunkter; historik ska bevaras.
- SettlementDocuments är uttryckliga verifierade revisionssnapshots; ännu ingen automatisk koppling till befintligt AccountingDocument eller bankimport. Inga historiska banklänkar kopieras, gamla index och tabeller bevaras. Beloppstak per betalning/dokument över flera fördelningar, aktuell dokumentrevision, källverifiering, behörighet, atomär samtidighetskontroll och append/release-use cases tillkommer i nästa etapp. Schema är inte ett färdigt skrivflöde och ingen kontantmetod aktiveras.
- Nya PostgreSQL-regressioner körs på både färsk och uppgraderad syntetisk databas. Snapshot uppdaterad explicit i avsaknad av lokal EF CLI; CI måste verifiera modellens överensstämmelse. Ingen staging-/produktionsmigration, merge eller deployment i denna PR.

## Etapp 7B: validerad mappning mellan betalningsdomän och persistens

- PaymentPersistenceMapper i Infrastructure mappar Payment, SettlementDocument och PaymentAllocation till och från separata EF-records. Domänens konstruktörer validerar återlästa SEK-belopp, identiteter och datum. PaymentDirection har explicita stabila heltalsvärden 0/1 enligt databaskontraktet.
- PaymentAllocation.Restore återläser bekräftad historik utan att skapa en ny bekräftelse; samma invariants skyddar konstruktion och återläsning. Mappning kräver rätt betalning och exakt historisk dokumentrevision, organisation, riktning och individuellt beloppstak. Ingen gissning av betalningsdag eller ändring av belopp. Audit-tidpunkter normaliseras uttryckligen till UTC och PostgreSQL:s mikrosekundprecision vid skrivmappning.
- Regressioner testar båda riktningarna, aktiva och frikopplade fördelningar, historik, återanvändning av frigjort belopp, och avvisning av ogiltiga eller felkopplade rader. Ingen ny migration, databasåtkomst, endpoint eller ändring av produktionsflöden. Komplett snapshots, auktorisering, verifiering av aktuella källor, transaktionella repositories, engångsregistrering och samtidighetskontroller återstår.

## Etapp 7C: transaktionella betalningsfördelningar

- ConfirmPaymentAllocation och ReleasePaymentAllocation i Application kräver explicit bekräftelse, giltig identitet och belopp samt serverklocka. IPaymentSettlementStore är ett avgränsat transaktionskontrakt, inte ett generiskt repository. Domänens PaymentAllocationPolicy beräknar fortfarande återstående belopp. EfPaymentSettlementStore använder separat context per operation, owner-medlemskap inom rätt organisation, komplett historik från båda berörda identiteter och PostgreSQL Serializable. Konflikter avvisas utan automatisk omkörning; frikoppling ändrar enbart release-fälten.
- Endast redan etablerade betalningsbevis och revisionssnapshots ingår. Om flera dokumentrevisioner finns avvisas bekräftelsen tills en auktoritativ aktuell revision kan väljas. Ingen gissning från befintlig bankimport, ingen registrering av nya källbevis, ingen API-registrering, ingen ledger och ingen ny migration. Serialiserbarhet skyddar mot konkurrerande skrivningar som använder detta use case; andra skrivvägar måste följa samma protokoll.
- CI kör faktiska PostgreSQL-regressioner för scope, behörighet, beloppsgränser, dubbletter, revisioner, releasehistorik, inkommande betalningar och två samtidiga bekräftelser för samma betalning respektive dokument. Nytt testflöde är explicit begränsat till CI:s disponibla testdatabas. Ingen staging eller produktion påverkas.

## Etapp 7D: persistens för ekonomiska händelser

- AccountingEvents är en separat, additiv snapshot-tabell för bekräftade betalningsfördelningar, med unikt (OrganizationId, AllocationId), tenantbunden främmande nyckel, belopp, betalningsdatum och full käll-/revisions- och registreringshistorik. En ny alternativ nyckel på PaymentAllocations möjliggör tenantbunden FK; tidigare migrationer och data ändras inte. AccountingEvent.Restore återläser endast historiska fakta. Mapper validerar domäninvariants och audit.
- RegisterSettlementEvent och EfAccountingEventStore registrerar exakt en händelse från redan etablerat aktivt betalningsbevis i serialiserbar transaktion, med owner-scope och entydig dokumentrevision. Frikoppling spärras när en händelse finns. Samtidig registrering/frikoppling ska inte båda lyckas; konflikter kräver ny granskning. Rättelser och journalföring ingår inte. Ingen automatisk registrering från bankimport eller befintligt UI.
- CI:s isolerade PostgreSQL-test täcker registrering, källdatum, delbelopp, dubblett, behörighet, released/revision, återläsning och konkurrerande frikoppling. EF-snapshot uppdaterad explicit; CI verifierar migrationskonsistens. Modellen skyddar use-case-vägen, inte godtyckliga direkta SQL-ändringar. Ingen staging-/produktionsmigration, merge eller deployment.

## Etapp 7E: konteringsförslag och räkenskapsperioder

- Additiva tabeller FiscalYears, FiscalPeriods, PostingProposals och PostingProposalLines. Unikt kalenderår per organisation, en period per månad, öppningsrevision bevarad vid intern låsning, tenantbundna FK till händelse och period. Ett bekräftat konteringsförslag per händelse; rader har ordning, kontokod, sida och exakt SEK-belopp. Ingen ledger eller rättelsemodell. Tidigare migrationsfiler oförändrade; EF-snapshot uppdaterad explicit och verifieras i CI.
- Öppning/låsning och förslagslagring använder avgränsade Application/Infrastructure-flöden. Datum och konteringsrader tillförs uttryckligen, inte härledda från AI, dokumentdatum eller betalningsdatum. Ingen kontroll mot kontoplan, kontantmetod eller momsregler ännu. Intern arbetslåsning är inte årsbokslut; återöppning/avslut och readiness kräver egna regler. Ingen API-aktivering.

## Etapp 7F: avgränsad brygga till befintlig bankmatchning

- ImportVerifiedBankSettlement / EfVerifiedBankSettlementStore tar en explicit ägarbekräftelse och separat verifierad betalningsdag för en aktiv, exakt, fullt företagsgranskad utgående SEK-fakturamatchning. Läser om bankrad, senaste review och aktuell dokumentrevision inom serialiserbar transaktion. Skapar Payment, SettlementDocument, PaymentAllocation, AccountingEvent och BankSettlementSource atomärt. Ingen automatisk kontering eller datumgissning; källans link-ID, bankrad och reviewversion sparas. Samma källrad/länk och redan importerade dokument avvisas.
- Detta är en intern, ej DI-registrerad brygga. Delbetalningar, blandade köp, inkommande och nettoutbetalningar behöver särskild källintegration. Frigöring/revision i äldre flöden efter registrering, deduplicering av överlappande kontoutdrag, auktoritativ källverifiering, rättelsepolicy och kontantmetoden måste lösas innan aktivering. Ingen historisk masskonvertering eller förändring av befintligt UI.
