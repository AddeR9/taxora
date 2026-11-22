# Åkarnet → Taxora: återgång och sanningsenlig hämtstatus

**Beslutat användarflöde, 2026-11.** Åkeriets ägare/administratör
loggar in en gång när Åkarnet kräver det. Taxora återgår därefter till
kundportalen och visar att arbetet fortsätter. Nästa månad ska själva
rapporthämtningen köras i bakgrunden utan en störande helskärmsladdning.

## Implementerat i denna PR

- Ny, **serverägd** `SyncRun` med åkeri, leverantör, månad, trigger,
  tillstånd, tidsstämplar och eventuell maskinläsbar felkod. Bara en
  **aktiv** körning per (åkeri, leverantör, månad) får finnas åt gången.
- Databasen begränsar **vilka statusvärden** som får lagras:
  `queued`, `awaiting_login`, `fetching`, `validating`,
  `completed`, `completed_empty` och `failed`. En framtida
  server-worker måste implementera och validera de **tillåtna övergångarna**
  mellan dessa lägen; statusordningen är ännu inte maskinellt tvingande.
- GET `/api/account/sync/activity` är läsbart endast av inloggad
  Taxora-användare med medlemskap i **exakt ett åkeri**. Flera åkerier
  kräver framtida explicit val. Returerna innehåller ingen extern
  e-post, cookie, session eller okontrollerat felmeddelande.
- Kundportalens statuskomponent visas **endast om det finns en riktig
  SyncRun från servern**:
  - `first_connection`, `reauthentication`: tydlig statusyta med steg.
  - `scheduled`, `automatic_retry`: diskret statusrad.
  - `awaiting_login` och `failed`: statiskt, begripligt meddelande
    utan falsk snurr-animation.
  - `completed_empty`: en tom månad är ett godkänt utfall.
- När företagaren klickar **Förbered Åkarnet-anslutning** syns en
  laddningsikon **endast under det verkliga API-anropet**.
  Svaret `pending_auth` berättar sanningen: inloggningen startas inte
  från Taxora ännu och ingen rapport hämtas.
- Portalen hämtar uppdateringar i öppet/aktivt fönster, oftare när en
  verklig körning är aktiv och annars mer sällan. Ingen påhittad
  procentindikator och ingen låst portal.
- Taxoras tidigare godkända landningssida, färgpalett och rapportdata
  förändras inte.

## Återstår för det fullständiga flödet

Den nuvarande Playwright-piloten i **PR #2** kör en lokal, separat
Chrome-instans. Den har **ingen serverkontrollerad återgång till Taxora**
och kan inte automatiskt göra webbläsarens UI till ett betrott bevis på
Åkarnet-identiteten.

Skapa en **separat integrations-PR** som implementerar:
1. Inloggad åkeriadministratör klickar `Anslut Åkarnet` och får en
   tidsbegränsad, engångsanvändbar autentiseringssession som är bunden
   till åkeriets ID och inloggade användare (serverkontrollerad).
2. En kontrollerad Playwright-/webbläsarsession för det åkeriet öppnas
   där användaren själv loggar in. Lösenord och sessionscookies får
   inte loggas, skickas till React eller hamna i Git.
3. En **betrodd serverconnector** läser Åkarnets autentiserade
   `Inloggad som:`-rubrik och kontrollerar samma identifierare som
   åkeriet tidigare bundit, via serverägd hemlig HMAC-nyckel.
4. När verifieringen är klar skickas en **serververifierad** händelse
   till rätt autentiseringssession. Portalen kan återfå fokus och visa
   ett *faktiskt* `SyncRun`, utan att godta ett "klar"-meddelande
   från popupfönstret som enda bevis.
5. Rapporten hämtas för korrekt period, kontrolleras och arkiveras på
   åkeriet. `SyncRun` flyttas via worker och UI visar de nya lägena.
   En nedladdad fil är inte automatiskt en bokföringsgodkänd rapport.
6. Nästa månad skapar serverns schemaläggare ett nytt `SyncRun`.
   Giltig Åkarnet-session → tyst bakgrundshämtning. Utgången session →
   `awaiting_login`, notis, inväntar återinloggning och fortsätter.

**Osäkerhet som ska lösas i nästa PR:** Åkarnet erbjuder inte bekräftat
OAuth-/redirect-flöde för Taxora. Ett nytt lokalt Chrome-fönster går
inte i sig att magiskt göra om till en betrodd hosted login-upplevelse.
Vilken säker användarassisterad webbläsar- och återgångslösning vi kan
driftsätta beror på Åkarnets faktiska beteende och användarvillkor.
Lova inte automatisk återgång förrän den är implementerad och provad.

## Tekniska beroenden

- PR #1 (EF-migreringar) → PR #8 (åkerimodell) → denna PR.
- PR #2 (Playwright) är separat. Den ska integreras med den betrodda
  serverprocessen i ett senare steg, inte klistras in i React.
- Endast utvecklings-/testdatabaser uppdateras via CI. Ta först backup
  av lokal PostgreSQL innan något migreras där.
