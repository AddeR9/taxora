# Skuggläge för automatisk bokföring

## Syfte och gräns

Målet är att ett underlag på sikt bokförs direkt när Taxora kan placera det, och att granskning blir undantaget. Skuggläget är första steget och bokför ingenting. Det mäter vad en automatisk bokföring hade beslutat och jämför med det en människa faktiskt godkände. Det ger en uppmätt felandel per typ av underlag innan någon automatik får släppas.

Skuggläget ändrar inga dokument, status, granskning, kontering eller journal. Ett fel i mätningen påverkar aldrig analysen. Det finns ingen koppling till `RegisterTaxiJournal` eller någon annan skrivare.

## Hur det fungerar

1. När analysen av ett kvitto eller en faktura är klar utvärderar `AutoPostingShadowPolicy` samma bedömning som granskningsflödet använder (`DocumentAssessmentPolicy`). Beslutet blir `WouldPost` eller granskning, med orsakskoder.
2. Villkoren för `WouldPost` är generella och leverantörsoberoende. Typen ska vara identifierad med ett konto, momsen ska vara angiven, betalningen ska vara känd (kort, kontant eller bank), valutan SEK, inga granskningsorsaker kvarstår, och ingen ny eller tvetydig kostnadstyp får vara föreslagen.
3. Första analysen sparas som en ögonblicksbild i `AutoPostingShadow`: beslut, orsaker, riskklass (`dokumenttyp/kategori/betalning`) och AI:ns värden för typ, valuta, belopp, moms, period och konto. Leverantör, filnamn och fri text sparas inte. Ögonblicksbilden skrivs inte om vid senare ändringar.
4. Rapporten jämför ögonblicksbilden med det slutliga, godkända underlaget. Den kräver att dokumentet är granskat och har ett godkänt kontoförslag.

## Rapport

`GET /api/admin/auto-posting-shadow` (superadmin) visar per riskklass antal utvärderade, godkända och ändrade underlag, ändringsandel och en övre 95 %-gräns (Wilson). För underlag som skickades till granskning visas per orsak hur många som godkändes utan ändring, alltså missad automatik.

Begränsningar:
- "Oförändrad" räknar även granskare som bekräftat förifyllda värden. Det är en optimistisk gräns, inte en sanning.
- Intervallen förutsätter oberoende dokument. Små klasser ger breda intervall. Ange ingen tröskel förrän klassen har tillräckligt många godkända underlag.
- Typ, valuta, belopp, moms, period och utgiftskonto jämförs. Betalkontot och den avdragsgilla momsen jämförs inte.
- Mätningen visar inte om bokföringen var rätt enligt skatteregler, bara om den ändrades av en människa.

## Drift

Funktionen är avstängd som standard. `AccountingAI__AutoPostingShadow=true` aktiverar den för nya analyser. Ingen retroaktiv utvärdering av äldre underlag. Använd ordinarie EF-migrering `20261220130000_AutoPostingShadow`. Den skapar bara en ny tabell och tas inte bort vid nedgradering, eftersom mätningshistoriken ska bevaras.

Kör `dotnet run --project tests/ExpenseValidationChecks`. CI kör även PostgreSQL-testet som verifierar ögonblicksbild, jämförelse med godkänt utfall, stabil ögonblicksbild och att inget dokument ändras.

## Nästa steg

Beslut om mandat, ansvar och accepterad felnivå ligger utanför koden och ska fattas först. Därefter kan en begränsad automatik införas för den klass som har uppmätt låg ändringsandel, med dagstak, avstängningsknapp och ångra.
