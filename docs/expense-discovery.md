# Öppen klassificering av utgifter

## Beslutsgräns

Lägg inga leverantörs- eller bankspecifika klassificeringsbeslut i den generella analysen. Isolera formatadaptrar. En beskrivning av ett köp är varken ett konto, ett momsbeslut eller bevis för att köpet hör till företaget.

ExpenseCategoryPolicy beskriver de inbyggda bokföringsfunktionerna. AI-schemat och adminformuläret läser samma kategorier. En typ utan konto kan visas med stöd i underlaget. Företagslokala typer är fria, namngivna observationer med eget ID. De skickas aldrig in som konton eller som godkända utgifter.

## Aktivering

Upptäcktsflödet för nya analyser är avstängt som standard. Aktivera med `AccountingAI__ExpenseDiscovery=true`. Embeddings och delning har egna separata brytare. Avstängning raderar inga tidigare observationer. Inbyggda kontoförslag finns kvar.

## Flöde och räckvidd

1. Nya kvitton och fakturor som passerar den ordinarie AI-kön får en normaliserad köpbeskrivning, föreslagen överkategori och ett textutdrag. Modellen får behandla dokumentet som data. Utdraget är modellens tolkning och kräver kontroll mot originalet.
2. För ett periodbestämt dokument med en vanlig eller okänd kostnad kan systemet söka inom företaget. Även en känd bred kategori kan ha en ny undertyp. En precis kategorisering utan lokala eller delade träffar öppnar inget nytt ärende. Tvetydiga fall och bristande evidens får ingen automatisk typ. Blandade dokument, intäkter, specialflöden och testunderlag ska hållas utanför lärandet.
3. En användare med behörighet att rätta företagets underlag eller en superadmin sparar ett allmänt namn. Det skapar ett lokalt exempel. Ett visat förslag blir aldrig sökbart bara för att det visats. En namnrättelse ändrar typen för ett exempel. En återkallelse tar bort just det exemplet ur kommande sökningar. Redan visade förslag är ögonblicksbilder.
4. Senaste händelsen per källdokument gäller. Källan måste ligga kvar med aktiv analys. Exkluderade källor och samma filhash filtreras bort. Revisionen skyddar mot parallella ändringar. Bokföringsbeslut, kopplingar och betalningar ändras aldrig av en typ. Återkallelse gäller framtida användning och är inte fysisk radering.
5. Adminvyn Nya kostnadstyper grupperar upp till 100 redigerbara underlag per sida och företag. Gruppindelningen är en hjälp för granskning. Varje beslut gäller ett enskilt underlag. Vyn visar antal, likhet och källreferenser. Matchningsantal mäter inte träffsäkerhet.

## Drift och test

Kör hela EF-kedjan inklusive ExpenseTypeRevisions, SharedExpensePatterns och ExpenseTypeAliases. Ingen vektordatabas krävs. Utan tilläggsinställning matchas exakt normaliserad beskrivning. AccountingAI__ExpenseEmbeddings=true aktiverar ett separat anrop för möjliga nya typer och redan klassificerade köp med användbart textunderlag. Det skickar den normaliserade köpbeskrivningen till OpenAI. AccountingAI__ExpenseEmbeddingModel tillåter endast text-embedding-3-small (standard) och text-embedding-3-large med 256 dimensioner. Vid annan modell loggas en varning utan konfigurationsvärdet och inget embeddinganrop görs; exakt matchning finns kvar. Källcitatet (Evidence) sparas i analysen och visas för granskaren efter längd- och kontrollteckenkontroll (max 180 tecken). Radbrytningar (CR och LF) normaliseras till mellanslag innan kontrollen; övriga kontrolltecken och för långa citat avvisas fortfarande. Siffror och skiljetecken i citatet tillåts. Citatet skickas aldrig till embeddingtjänsten eller kopieras till delade mönster. Bara Description används för exakt matchning och embedding: mellanslagsavgränsade ord med siffror, @, :// eller www. tas bort, avslutande . , ; : tas bort från kvarvarande ord, och befintligt teckenfilter tillämpas. Minst tre bokstäver måste återstå. Filtret kan minska siffer- och identifierarläckage men identifierar inte personnamn och garanterar inte anonymitet. Bedöm behandling, kostnad och lagring innan aktivering. Vektorer och rättelser behandlas som kunddata. Vektorer sparas i analys och revisionshistorik. Ingen automatisk delning eller modellträning.

Adminvyn visar en varning när aktiva exempel tillhör en annan vektorrymd än den aktuella. API:t returnerar aktuell vektorrymd (null när embeddings är avstängda eller modellen inte stöds) samt aggregerat antal aktiva exempel per Space från CurrentExpenseExamples, inklusive null för exempel utan vektor. Inga exempeltexter ingår i aggregatet. Exempel i äldre vektorrymder kan fortfarande matchas exakt. Ingen retroaktiv indexering ingår: omindexering skulle kräva att gamla beskrivningar skickas till en extern tjänst och måste vara ett separat, medvetet beslut.

PostgreSQL jämför hela det aktiva lokala minnet före urval. Sökningen använder real[] och exakt cosinusberäkning utan pgvector. Kostnaden ökar med antalet exempel och behöver mätas före bred aktivering. Högst fem skilda typer visas. 0,78 för förslag, 0,06 i marginal och 0,86 för gruppering är preliminära värden. Likhet är inte en sannolikhet. Olika vektormodeller jämförs inte. Vid nätverksfel används exakt matchning.

Kör dotnet run --project tests/ExpenseValidationChecks för tester med simulerade modellsvar. CI kör även PostgreSQL-testet mot en isolerad tjänst. Det visar att ett sparat namn återfinns, att ett annat företag inte får träff och att återkallelse fungerar. Ett separat fall provar semantisk hämtning och en orelaterad kostnad med simulerade vektorer i PostgreSQL.

Före bred aktivering behövs upprepade blindtester med helt utelämnade kategorier och utfärdare. Jämför samma analys med och utan ett enda tidigare granskat exempel. Rapportera sökträff bland fem, rätt toppval, falska träffar på okända och orelaterade köp, andel avstådda beslut och kostnad. Frys minnet för varje test. Uteslut testkällor och nära dubbletter. Ingen förbättring på riktiga underlag är visad av syntetiska tester.

## Separat beslut om delning

AccountingAI__SharedExpensePatterns är avstängd som standard. Vid aktivering kan en superadmin se kandidater med samma namn från minst två olika företag och två olika användare. Adminrättelser räknas inte som oberoende stöd. En kandidat ger aldrig i sig en träff i ett annat företag.

En superadmin formulerar två nya allmänna texter och intygar att de är anonymiserade. Granskningen är manuell. Bara den publicerade frasen och benämningen används för exakt matchning vid utebliven lokal träff. Källreferensen är mönstrets ID. Lokala exempel, dokument-ID:n och vektorer ingår inte. Publicering och återkallelse är separata beslut som loggas. Återkalla ett mönster för att stoppa nya förslag. En lokal rättelse ändrar inte i sig redan publicerade mönster.

## Lokala alias

Superadmin kan välja ett företag under Nya kostnadstyper och koppla ett alternativt namn till en annan aktiv typ i samma företag. Namnen räknas som samma förslag vid kommande sökningar. Kedjor och cykler tillåts inte. Ångra via samma vy. Om måltypen inte längre har ett aktivt exempel används ursprungsnamnet. Sammanslagning ändrar inga gamla beslut eller gemensamma mönster.

## Offlineutvärdering

Kör `dotnet run --project tests/ExpenseValidationChecks -- --expense-benchmark /absolut/sökväg/snapshot.json` med en fryst, kvalitetssäkrad lokal datamängd. Inga nätverksanrop eller databasskrivningar görs av detta kommando. Lägg aldrig kunddata eller vektorer i Git.

JSON-objektet har fälten `space` (modell och dimension), `memory` (en rättelse per typ, minst två typer) och `probes` (oberoende testfall). Båda listorna består av objekt med `id` och `type` som UUID, pseudonymerna `issuer`, `template` och `dedupeGroup`, normaliserad `description` och `vector` som numerisk lista. Varje testtyp ska finnas i minnet. Använd separata identiteter och grupper baserade på verklig utfärdare, mall och närliggande dubbletter. Kör separata frysta ögonblicksbilder för olika företag och modellversioner.

Varje testfall körs först utan sin egen typ och sedan med ett granskat exempel. Facit används endast för uppdelning och mätning. Jämför exakt text mot text plus vektorer. Resultatet visar korrekt typ bland fem, rätt toppval, rätt visat förslag, förslag till onödig ny typ, tvetydighet och felaktiga träffar när typen saknas. Varje andel avser alla testfall. Från tio utfärdare redovisas även explorativa 95-procentiga intervall med 2 000 omdragningar på utfärdarnivå. Detta är inte ett krav på statistisk styrka.

Testet mäter hämtning och beslut efter extraktion. Det mäter inte OCR, modellens förmåga att upptäcka nya köp i original, verklig dubblettfrekvens efter granskning eller kvalitet på skattebeslut. CI använder konstruerade fel för att verifiera räknarna. Trösklarna är fortfarande okalibrerade.
