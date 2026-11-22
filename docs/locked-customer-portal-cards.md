# Taxora kundportal – LÅST GODKÄND BASLINJE

**Status: LÅST / GODKÄND av produktägaren 2026-11-22.**

Denna baslinje avser den fungerande lokala pilotversionen med återställda Kort 1 och Kort 2 samt bibehållen Åkarnet-rapporthämtning. Ändra inte fält, beteenden, flöden eller godkänd visuell utformning utan ett uttryckligt nytt beslut från produktägaren.

## 01 · KONTO
- Kortets rubrik **Ditt Taxora-konto**, med bolagsnamn, förnamn och efternamn.
- **Spara uppgifter** skriver till backend och värden läses tillbaka från databasen efter omladdning.
- Bolagsnamnet tillhör åkeriet (`Organizations.DisplayName`).
- För- och efternamn tillhör inloggad användare (`Users.FirstName`, `Users.LastName`).
- Visar användarens verifierade inloggningsadress; inga Google-länkningsåtgärder ska ersätta formuläret.
- Självifyllda företagsuppgifter är inte juridisk verifiering.

## 02 · REDOVISNINGSCENTRAL
- Rubrik **Anslut din redovisningscentral**.
- Radioval **Åkarnet** och **Novacab**.
- Valet lagras per åkeri i `Organizations.SelectedReportingCenterId`.
- Åkarnet visar verklig verifierad kontostatus, status för sparad session och rätt återanslutningsåtgärd.
- Novacab anges tydligt som framtida integration; ett radioval är aldrig liktydigt med aktiv anslutning.
- Byte av radioval får **inte** radera, ändra eller avsluta befintliga Åkarnet-sessioner, verifierade identitetsbindningar, månadsrapporter, dokument eller byråbehörigheter.

## LÅSTA ANGRÄNSANDE FUNKTIONER
- Behåll Taxoras godkända svenska myndighets-/finansutseende (marinblå #0C2344, gul #F6C844, vitt och ljusgrått; inga glöd- eller gradientomdesigner).
- Behåll den befintliga dashboardens kortplacering, månadsrapporttabell och byrådel.
- En aktiv Åkarnet-hämtning åt gången, realtidsstatus, utgången session → ny inloggning, säker timeout och återställning.
- Behåll stödet för Åkarnets historiska **Tidsintervall** med Telerik-kalender, verifierade datumsgränser och separat bekräftelse före exportsökning.
- Behåll historiska underlag och verifierat tomma månader. Ingen tyst destruktiv databasmigrering.

## KVALITETSGRIND VID FRAMTIDA ÄNDRING
1. Jämför alltid mot denna baslinje och ändra bara det uttryckligen efterfrågade.
2. Kör React/TypeScript, .NET/EF/PostgreSQL migrationstester och relevant Åkarnet-konnektor-test.
3. Kontrollera existerande databasprofilkolumner – migrationsuppgraderingen använder `ADD COLUMN IF NOT EXISTS` och bevarar sparade namn.
4. Verifiera i kundportalen att Kort 1 sparar/laddar, Kort 2 sparar val utan att bryta Åkarnet, och rapporter fortfarande kan hämtas.
5. Inga orelaterade branch-merge, visuella omdesigner eller databasåterställningar utan godkännande.

**Ändringspolicy:** Produktägaren måste uttryckligen låsa upp berört beteende för en vidare ändring. PR till `develop` är för granskning och ska inte mergas automatiskt.
