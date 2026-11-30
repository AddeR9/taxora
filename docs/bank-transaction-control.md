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
