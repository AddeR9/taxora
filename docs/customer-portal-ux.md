# Godkänd kundportal – UX-implementering

Den här förändringen gäller **endast kundportalen** och utgår från den
befintliga React-layouten och skissen som godkändes 20 november 2026.

- Samma vita toppmeny, befintlig Taxora-logotyp och utloggning.
- Samma tre sammanfattningspaneler: konto, Åkarnet och rapporter.
- Månadsrapporttabell med årsväljare och statuschips.
- Anslutningskort: Åkarnet hämtas från API. Uber och Bolt visas **som planerade**.
- Redovisningsbyrå visas från befintlig behörighetsskyddad API-koppling.
  Knappen **Hantera byrå** öppnar tidigare funktionalitet för att välja,
  bjuda in eller återkalla åtkomst; inga befintliga byråflöden har tagits bort.
- Inga ändringar av godkänd landningssida eller av global `src/styles.css`.
  Nya regler finns i `src/dashboard.css`.

## Datakvalitet är en del av UX

Den nuvarande `GET /api/account/reports` returnerar endast
`id`, `period`, `source`, `status` och `createdAt`. Den **returnerar inte**
antal körpass, inkört belopp, moms, originalfil eller förhandsgranskning.

Därför visar tabellen **–** för saknade nyckeltal. För en **verifierad tom
månad** (`completed_empty`/`no_activity`) visas 0 körpass och 0 kr.
En månad **utan en rapportpost** visas som `Inte hämtad`, aldrig som
`Hämtad – ingen aktivitet`. Endast `completed`/`verified` presenteras som
`Hämtad`; `downloaded` och `pending_review` blir `Under kontroll`.

Ögon- och nedladdningsknappar är **avaktiverade tills ett säkert
dokument-API finns**. Ingen fejkat fungerande knapp eller fiktiv data.

Årsväljaren inkluderar nuvarande och föregående år samt år från riktiga
rapporter; tabellen visar endast avslutade månader för innevarande år,
och kan fällas ut till fler än de första sex raderna.

Åkarnet visas som `Ansluten` **endast** om servern returnerar
`connected: true` med verifierad extern identitet.
Att den lokala Playwright-piloten lyckades ändrar **inte** API-statusen.

## Kommande backend-arbete – separat PR

1. Migrera till organisationsägda rapporter och anslutningar när
   organisationsmodellen är beslutad.
2. Ge `MonthlyReport` verifierat `TripCount`, totalbelopp, moms och
   dokumentreferens; importera inte obekräftade Excel-siffror.
3. Lagra en verifierad tom månad som separat klar status även om
   dokument saknas.
4. Lägg till auktoriserade förhandsgransknings-/nedladdningsendpoints
   och byt ut de avaktiverade knapparna.
5. Separat rollbaserad redovisningsportal som inte visar kundens
   Åkarnet-panel; den här PR:en tar inte bort den nuvarande byråvyn.
