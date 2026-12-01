# Accounting Core – stegvis refaktorering

## Mål
En modulär monolit i befintlig .NET-backend. Importer och AI lämnar källfakta och förslag, domänregler fattar beslut, portaler visar bedömningar. Original, organisationsisolering, revisioner, granskningsbeslut och bokföringshistorik bevaras. Ingen ny automatisk kontering.

## Etapp 1: gemensam dokumenttaxonomi
- ExpenseCategoryPolicy äger befintliga preliminära kontoförslag och tillåtna manuella rättningskategorier.
- PostingSuggestion och AdminCorrections använder samma policy men behåller sina olika bevis- och behörighetskrav.
- Specialhantering för leasing, lån, blandade köp och testdokument bevaras. Ingen förändring av JSON-kontrakt, databas eller frontend.
- Bankkategorier har ännu separat semantik: exempelvis insurance är en osäker bankkategori, inte verifierad vehicle_insurance. Ingen tyst översättning.

## Etapp 2A: gemensam dokumentbedömning (read-only)
- DocumentAssessmentPolicy är en ren funktion; DocumentAssessment översätter lagrade dokument och hint-JSON till fakta.
- Företagarens dokument-API och adminens dokumentdetalj exponerar samma bedömning för samma dokumentrevision; adminens befintliga diagnostik och företagets befintliga kandidatur/validering/kontoförslag använder policyn.
- Kostnadstyp, klassificeringsstatus, momsstatus, konteringsförslag och befintlig kontering hålls isär. Saknad moms är inte noll moms. Klassificeringen beskriver lagrat förslag, inte bekräftad affärshändelse.
- Befintliga API-fält, kandidatur, granskningsrouting, kostnadssummor, skrivbehörigheter, finansierings-/leasingregler och databas bevaras. Nytt additivt assessment-fält; React och byråns skrivflöden är inte migrerade ännu.
- Syntetiska regressionstester täcker försäkring, saknat konto, moms, omtolkning, fel, typkonflikt, testdokument, lån, leasing och intäkter. Ingen kunddata i Git.

## Etapp 3A: dokumentdatum och fakturans datumfakta
- DocumentDatePolicy äger befintlig tolkning av utställande-/köpdatum och månadssortering. Ingen förändring av den befintliga placeringen.
- AI extraherar separat aktuellt förfallodatum och aktuell tjänste-/försäkringsperiod, inte hela kontraktet eller framtida delbetalningar. De nya fakta sparas som valfria förslag i befintlig hint-JSON, med ankare i fakturadatum. Ingen migration eller automatisk omtolkning av äldre underlag.
- Företagar- och admin-API exponerar samma dates-vy. Förslag visas endast när dokumenttyp och datum överensstämmer; manuell datumrättning kan annars göra förslaget inaktuellt. Saknade eller osäkra fakta förblir okända. Administrativ ersättning av hint kan ta bort förslag; detta återställer inte tidigare verifierade dokumentfält.
- Betalningsdatum måste komma från separat verifierad bankhändelse eller annan betalningsevidens. Bokföringsperiod är ett senare beslut utifrån bokföringsmetod och händelse. Ingen ny bankmatchning, ekonomisk periodisering, ändrad månadssumma eller ny UI i denna etapp.
- Syntetiska tester täcker datumroller, manuellt flyttad månad, inaktuella förslag, okända datum, omvänd period, framtida förfallodatum och felaktigt fakturadatum.

## Etapp 4A: gemensam leverantörsidentifiering
- MerchantIdentityPolicy normaliserar banktexter och dokumentleverantörer; BankMerchantKnowledge är gemensamt kuraterat register för bankförslag och kända identiteter. Tidigare matchningsalias bevaras, Protector läggs till som kontrollerad identitetsalias. Ingen identifiering genom delsträng eller kunddata.
- BankMerchantRules och BankDocumentMatching använder gemensam normalisering och aliasregister; dokument-API för företag och admin exponerar samma additiva supplierIdentity-förslag. Okända namn förblir okända i identitetsfältet. Befintlig exakt lokal matchningsfallback, datumfönster, belopps- och unikhetskrav bevaras.
- PR #52:s administratörsgodkända bankkunskap finns ännu på separat branch. Integrera den senare med samma normalisering, inte genom ett nytt globalt register. Organisationslokal inlärning behåller striktare nycklar och separat betydelse; inga kundspecifika beslut delas.
- Ingen automatisk kostnad, moms, kontering eller matchningsbekräftelse. Ingen migration eller UI-ändring.

## Etapp 5A: bankavstämning över månadsgränser
- Samma matchningsmotor och befintliga bekräftelse- och release-flöden används. Faktura med aktuellt AI-föreslaget förfallodatum får ett separat matchningsankare inom 120 dagar efter utställandet; båda ankarna har befintligt ±3 dagars toleransfönster. Exakt belopp, leverantör och ömsesidig unikhet krävs fortfarande. Inget datum ersätts.
- Bredare, begränsade databasfönster inkluderar konkurrerande betalningar även från andra månader/konton; hela kandidatsetet måste rymmas inom befintliga gränser. Både datumankare för samma dokument räknas som ett dokument. Enbart förfallodatumträffar visas som förslag och exkluderas från masskoppling; API avvisar blandad masskoppling med sådana förslag.
- Befintliga revisionskontroller, organisationsgränser, seriell transaktion och unika aktiva länkar bevaras. Ingen automatisk länk, bokföring, moms, ny sammanslagen månadssumma eller ny tabell. Betalning 30 december matchas inte enbart utifrån förfallodatum 1 november. Delbetalningar, mycket sena betalningar och manuellt kontrollerade referenser är separata kommande fall.
- Tester täcker månadsgränser, konkurrerande betalningar/underlag, saknad förfallodag, fel belopp/leverantör, dubbla ankare och sökfönster.

## Etapp 6A: preliminär dokumentkostnad i backend
- DocumentCostPolicy äger klassning som kostnadsunderlag/privat/finansiering/leasing och belopp baserat på samma validerade läsmodeller som dokument-API:t. Beloppen är preliminära och inte bokföring. Bekräftade fördelningar, lån och leasing beräknas server-side.
- API levererar ett additivt costAssessment-fält bundet till dokumentrevisionen, även efter fördelnings-, låne- och leasingbekräftelse. React använder serverns klassning och belopp för aktuella revisioner; inaktuellt eller null-resultat räknas inte. Befintlig klientlogik för äldre API-svar/testfixtures finns tillfälligt kvar.
- Månadsaggregering, säker summering och ekonomisk dubblettkontroll över flera dokument kvarstår i React tills nästa etapp; inga ändrade bank- eller intäktssummor, migrationer eller bokföringsbeslut. Syntetiska backend- och UI-tester tillagda.

## Etapp 6B: serverberäknad månadsöversikt
- MonthlyCostPolicy aggregerar DocumentCostPolicy-resultat med decimalbelopp i ören, tidigare dubblettfingeravtryck (ursprunglig leverantör, datum, brutto, valuta) och samma konservativa regler för saknade/privata/oklassificerade underlag. Dubbletter utelämnas från summan, inte från dokumentlistan. Detta är inte en verifikation eller en sammanslagen bank-/bokföringssumma.
- Ett tenant-isolerat GET /api/accounting-documents/cost-months?year=... beräknar alla tolv månader från samma dokumentläsning. Om mer än 10 000 dokument finns i året returneras inget partiellt resultat. Dokument-ID, revision, analysstatus och status följer med för jämförelse mot listan.
- React använder ett och samma serverresultat för månadskort och expanderad dokumentlista. Vid ändring, pågående uppdatering, fel eller olika dokumentversioner visas ingen gammal summa. Ingen lokal ekonomisk fallback i dessa vyer. Äldre kostnadssummering behålls tillfälligt i test-/kompatibilitetskoden inför slutlig städning.
- Syntetiska backend- och UI-tester täcker dubbletter, företagsandel, privata underlag, saknade belopp, exakta ören, tomma månader och inaktuella snapshots. Bankbetalningar visas fortfarande separat; inga migrationer eller bokföringsbeslut.

## Etapp 7A: gemensam dokumentläsmodell för portaler
- DocumentReadModel flyttar befintliga fördelnings-, finansierings-, leasing- och kostnadsläsmodeller ur företagarendpointen. Samma regelkod används fortsatt vid befintliga bekräftelse- och förhandsgranskningsflöden.
- Företagar-, admin- och byrå-API exponerar samma revisionsbundna portalAssessment med kostnadstyp, klassificeringsstatus, kostnadsbedömning, momsuppgifter, föreslagna datum och granskningsstatus. Byråns befintliga Visible-query, behörigheter, pagination och skrivflöden bevaras; adminrouting är fortsatt rollspecifik.
- Gemensamma svenska presentationstexter används i företagets dokumentlista, adminens detalj och byråns dokumentlista/granskningsvy. En identifierad kostnadstyp är inte en godkänd granskning eller kontering. Inaktuell bedömning visas inte som aktuell.
- Ingen förändring av konteringsbehörighet, journal, historik, migration eller ekonomisk periodisering. Äldre hint-/postingfält och specialiserade formulär bevaras för kompatibilitet. Adminens åtgärdshistorik, gemensamma månadssiffror i byrå/admin och PR #52-integration återstår.

## Etapp 8A: avveckling av dokumentkostnadslogik i React
- Tar bort klientens äldre kostnadsklassificering, kontroll av fördelning/lån/leasing, dubblettfingeravtryck och månadssummering. costSummary.ts innehåller nu enbart typer, revisionskontroll, serverbaserade presentationsfunktioner och formatering. Ingen lokal ekonomisk fallback vid utebliven serverbedömning.
- Tar bort det gamla isExpenseCandidate-fältet från företagets klienttyper och optimistiska uppdatering. Backendens kompatibilitetsfält finns kvar för andra konsumenter tills separat kontraktsgranskning.
- Ekonomiska regressionsfall flyttas till .NET-testsviten, där de verkliga reglerna körs. UI-tester verifierar att serverns beslut visas utan lokal omtolkning, även när bedömning saknas eller är inaktuell. Bankens UI-förslag och inmatningsformulär bevaras.
- Ingen migration, förändring av konteringsbeslut eller deployment. Referensgranskning omfattar ändrade klientfiler; fullständig kompilering och alla sex CI-kontroller krävs före staging. Återstående delområden (adminhistorik, bank-/dokumentavstämning, PR #52 och byråns månadssiffror) ingår inte i denna kodstädning.

## Nästa etapper
1. Inventera samtliga beslutsvägar för dokument, bank och admin. Regressionstesta verkliga felmönster med syntetiska fixtures (inte kundunderlag). Särskilj identifierad kostnad från bokföringsklar kostnad.
2. En gemensam dokumentbedömning med explicita granskningsorsaker, separat momsstatus, skydd för verifierade fält och versionshanterade beslut. Flytta ekonomiska beräkningar från React stegvis, efter jämförelsetester.
3. Separera fakturadatum, förfallodatum, tjänsteperiod, betalningsdatum och bokföringsperiod. Saknade fakta är okända; ingen gissning eller periodflytt utan underlag. Bokföringsmetod och periodisering hanteras separat.
4. Samordna leverantörsidentitet och bankavstämning. Faktura och betalning är separata bevis för en affärshändelse; koppling kräver tillräcklig evidens och versionskontroll. Ambiguitet, delbetalningar och flera liknande fakturor får inte ge dubbelräkning.
5. Gemensam read model för månadsöversikt, kostnadsförslag, admin och byrå. Skilj föreslaget, bekräftat, avstämt och bokfört. Logga begärd AI-omtolkning separat från slutförd bedömning, samt faktiska ändringar.
6. Avlägsna gamla kodvägar först när ersättningen verifierats och data-/API-kompatibilitet säkerställts.

## Acceptansfall före senare beteendeändringar
- Syntetisk försäkringsfaktura med utställandedatum i september, förfallodatum i november och separat bankbetalning i december. Bevara samtliga datum; ingen betalningskoppling enbart på namn eller belopp.
- Försäkring utan uttrycklig moms, okänd moms, blandad telefoni, amortering/ränta, leasing och testdokument bedöms separat.
- Samma dokumentrevision ger samma klassificering i admin och företag. Företags-/privatbeslut och definitiv bokföring får inte skrivas över av AI.
- Två möjliga bankmatchningar för samma faktura blir en avvikelse, inte två kostnader.
- Oförändrade fält presenteras inte som faktiska rättningar.

## Leveransgrind
Alla sex workflows gröna för exakt PR-commit före staging. Testa syntetiska fall samt den faktiska avvikelsen i staging med behörig användare. Inga destruktiva migrationer, produktionsdeployment eller automatisk merge.
