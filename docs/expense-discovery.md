# Öppen klassificering av utgifter

## Beslutsgräns

Lägg inga leverantörs- eller bankspecifika klassificeringsbeslut i den generella analysen. Isolera formatadaptrar. En beskrivning av ett köp är varken ett konto, ett momsbeslut eller bevis för att köpet hör till företaget.

ExpenseCategoryPolicy beskriver de inbyggda bokföringsfunktionerna. AI-schemat och adminformuläret läser samma kategorier. En typ utan konto kan visas med stöd i underlaget. Företagslokala typer är fria, namngivna observationer med eget ID. De skickas aldrig in som konton eller som godkända utgifter.

## Flöde och räckvidd

1. Nya kvitton och fakturor som passerar den ordinarie AI-kön får en normaliserad köpbeskrivning, föreslagen överkategori och ett textutdrag. Modellen får behandla dokumentet som data. Utdraget är modellens tolkning och kräver kontroll mot originalet.
2. För en okänd kostnad på ett periodbestämt dokument söker systemet inom företaget. Tvetydiga fall och bristande evidens får ingen automatisk typ. Blandade dokument, intäkter, specialflöden och testunderlag ska hållas utanför lärandet.
3. En användare med behörighet att rätta företagets underlag eller en superadmin sparar ett allmänt namn. Det skapar ett lokalt exempel. Ett visat förslag blir aldrig sökbart bara för att det visats. En namnrättelse ändrar typen för ett exempel. En återkallelse tar bort just det exemplet ur kommande sökningar. Redan visade förslag är ögonblicksbilder.
4. Senaste händelsen per källdokument gäller. Källan måste ligga kvar med aktiv analys. Exkluderade källor och samma filhash filtreras bort. Revisionen skyddar mot parallella ändringar. Bokföringsbeslut, kopplingar och betalningar ändras aldrig av en typ. Återkallelse gäller framtida användning och är inte fysisk radering.
5. Adminvyn Nya kostnadstyper grupperar upp till 100 redigerbara underlag per sida och företag. Gruppindelningen är en hjälp för granskning. Varje beslut gäller ett enskilt underlag. Vyn visar antal, likhet och källreferenser. Matchningsantal mäter inte träffsäkerhet.

## Drift och test

Använd ordinarie EF-migrering för ExpenseTypeRevisions. Ingen vektordatabas krävs. Utan tilläggsinställning matchas exakt normaliserad beskrivning. AccountingAI__ExpenseEmbeddings=true aktiverar ett separat anrop för okända typer med textunderlag. Det skickar den normaliserade köpbeskrivningen till OpenAI. Bedöm behandling, kostnad och lagring innan aktivering. Modellens utelämnande av identifierare är ingen garanti för anonymitet. Vektorer och rättelser behandlas som kunddata. Vektorer sparas i analys och revisionshistorik. Ingen retroaktiv indexering. Ingen automatisk delning eller modellträning.

Upp till 500 exempel jämförs per analys med exakt beskrivning prioriterad. Högst fem skilda typer visas. 0,78 för förslag, 0,06 i marginal och 0,86 för gruppering är preliminära värden. Likhet är inte en sannolikhet. Olika vektormodeller jämförs inte. Vid nätverksfel används exakt matchning.

Kör dotnet run --project tests/ExpenseValidationChecks för tester med simulerade modellsvar. CI kör även PostgreSQL-testet mot en isolerad tjänst. Det visar att ett sparat namn återfinns, att ett annat företag inte får träff och att återkallelse fungerar. Ett separat fall provar semantisk hämtning och en orelaterad kostnad med simulerade vektorer i PostgreSQL.

Före bred aktivering behövs upprepade blindtester med helt utelämnade kategorier och utfärdare. Jämför samma analys med och utan ett enda tidigare granskat exempel. Rapportera sökträff bland fem, rätt toppval, falska träffar på okända och orelaterade köp, andel avstådda beslut och kostnad. Frys minnet för varje test. Uteslut testkällor och nära dubbletter. Ingen förbättring på riktiga underlag är visad av syntetiska tester.

## Separat beslut om delning

AccountingAI__SharedExpensePatterns är avstängd som standard. Vid aktivering kan en superadmin se kandidater med samma namn från minst två olika företag och två olika användare. Adminrättelser räknas inte som oberoende stöd. En kandidat ger aldrig i sig en träff i ett annat företag.

En superadmin formulerar två nya allmänna texter och intygar att de är anonymiserade. Granskningen är manuell. Bara den publicerade frasen och benämningen används för exakt matchning vid utebliven lokal träff. Källreferensen är mönstrets ID. Lokala exempel, dokument-ID:n och vektorer ingår inte. Publicering och återkallelse är separata beslut som loggas. Återkalla ett mönster för att stoppa nya förslag. En lokal rättelse ändrar inte i sig redan publicerade mönster.
