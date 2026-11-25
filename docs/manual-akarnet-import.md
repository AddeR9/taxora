# Manuell Åkarnet-import (staging)

- XLS/XLSX från Åkarnet använder samma kalkylator och rapportmodell som hämtade rapporter. Ingen AI eller aktiv Åkarnet-session behövs.
- Originalet sparas i privat objektlagring; källprefixet manual: innehåller organisationens ID och dokument-ID. Läsning verifierar storlek och SHA-256. Kunden och aktiv byrå använder samma behörighetskontroller.
- Endast en entydig avslutad månad med beräkningsbara rader importeras. Tomma exporter saknar verifierbar period och måste hanteras separat. Det går inte att styrka att filen kommer från rätt konto eller är komplett bara från Excelstrukturen. Byrån bekräftar det vid granskning.
- Samma innehåll/period ger idempotent svar, och tidigare oavslutade manuella Excelunderlag kan flyttas genom explicit återuppladdning. Historik och original bevaras. Annan rapport för samma period, inklusive automatisk hämtning efter manuell import, ersätts inte utan framtida jämförelse- och versionsflöde.
- Testa i staging med fiktiv rapport: två månader med identiskt filnamn, samma fil med ändrat namn, återuppladdning av tidigare exkluderad/ogranskad Excel, manuell sedan automatisk identisk och ändrad rapport, trasig Excel, fel period, tom rapport, två samtidiga importer, olika organisationer, utgången session, nedladdning och byrågranskning. Kontrollera att ingen AI-token debiteras, att rapporten syns i rätt månad och att inget kostnadsunderlag skapas.
- Ingen schemaändring. Ingen SIE-export, bokföring eller automatisk ersättning av godkända källor.
