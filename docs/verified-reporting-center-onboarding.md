# Taxora – anslut redovisningscentralen (auth-first)

## Beslut

En normal taxiföretagare väljer **en primär redovisningscentral** via
radioknappar i kort 02. Rubriken ska vara **Anslut din redovisningscentral**
(svenska) / **Connect your reporting center** (engelska).

Kunden ska inte få en grön framgångsbekräftelse för ett radioval.
En koppling räknas som **Ansluten** först efter färdig, verifierad
inloggning mot rätt extern identitet. Historiska rapporter får
inte begäras i portalen innan denna verifiering; redan köade månader
och återanslutningsbehov får däremot inte försvinna.

## Genomfört i denna PR

- Byter rubrik, förklaringar och CTA i kort 02 och i svensk/engelsk
  översättningskatalog.
- En radioknapp sparar bara `PreferredReportingCenterId` på kontot:
  det påverkar inte en befintlig session, redovisningsbyrå eller källa.
- Visar `Inte ansluten`, `Inloggning ej slutförd`,
  `Ansluten` eller `Kräver inloggning` från **API-status**,
  inte från radioknappens `selected`-värde.
- Visar `Anslut till Åkarnet` eller `Återanslut till Åkarnet`.
  Knapparna är avsiktligt **inaktiva** tills verifierad
  serverinloggning finns; tydlig förklaring intill.
- `canPrepareConnection=false` i centralkatalogen och
  `canAuthenticate=false` i Åkarnet-endpointen.
- `POST /api/account/akarnet/request` returnerar **503**
  med koden `akarnet_auth_unavailable` utan att skriva
  `pending_auth` i databasen eller låtsas ha startat en session.
- `AkarnetConnectionValidity.IsVerified` kräver samtidigt
  `Status=connected`, betrodd `ExternalAccountKey`,
  `LastAuthenticatedAt` och referens till serverlagrad session.
  Samma kontroll används av kundportalens status, centralkatalogen
  och rapportköns logik.
- Historiska rapporter visas, men `Begär Åkarnet-underlag`
  är inaktiv tills en verifierad källa finns. Backend kräver
  samma verifiering på `POST /api/account/reports/requests`
  och ger **409** med `source_auth_required` om den saknas.
  **Redan sparade jobb raderas eller förlorar aldrig sin period.**
- Ingen databasstruktur har ändrats här. Ingen ny Docker-container
  eller migration behövs för just denna PR. Tidigare PR #4/#5
  kräver fortfarande sina redan dokumenterade uppgraderingar.

## Säker statusövergång (mål)

```text
Inte ansluten
    | Anslut (verklig serverkoppling)
    v
Väntar på inloggning
    | Verifierad autentiserad Åkarnet-identitet + säker sessionsreferens
    v
Ansluten ------ utgången session / nekad åtkomst ----> Kräver inloggning
    ^                                                     |
    | samma externa identitet verifierad igen              |
    +-----------------------------------------------------+
```

Första inloggningen ska ske via ett isolerat, betrott
serverkontrollerat flöde. Ta aldrig emot en extern identitet eller
`connected=true` direkt från React. Sessionscookies/lösenord
får inte skickas i API-svar, commit-historik eller loggar.

När en **verklig** serverconnector har verifierat en återinloggning
mot samma bundna konto kan den anropa
`ReportSyncQueue.ResumeAfterVerifiedReauthenticationAsync` för
att återköa missade månader i rätt ordning. Validering och persistens
av session + extern identitet måste ske innan uppdateringen.

## Vad återstår för ett verkligt aktiverat "Anslut"

Playwright-piloten i PR #2 är lokal och kräver **manuell inloggning
i ett separat Chrome-fönster**. Den använder en lokal verifieringsfil
som inte kan dela bevis med Taxoras server eller en annan kund.
Den är därför inte en produktionssäker autentiseringsconnector.

För att aktivera knappen behövs bland annat:

1. Ett autentiseringsflöde som knyts till inloggad Taxora-kund/
   verifierat företag, skyddar mot account switching och cross-user
   session-misbindning.
2. En **betrodd** per-kund Playwright-worker eller officiellt API
   med verifierad extern identitet, sekretesskyddad session,
   CSRF-/replay-skydd och isolerad arbetsmiljö.
3. En verklig signal för färdig inloggning; registrera först därefter
   `LastAuthenticatedAt`, `ExternalAccountKey`,
   `SessionSecretReference` och `Status=connected`.
4. Verifiera att en exporterad fil gäller exakt rätt företag och
   tidsintervall innan rapporten godkänns.
5. Hantera utgången session och återuppta sparade jobb.
6. Först **därefter** sätts `CanPrepareConnection` /
   `canAuthenticate` till true och en aktiv CTA läggs till i UI:t.

Vi har **inte** skapat dessa autentiseringssteg i denna PR och
hävdar därför inte att Åkarnet kan logga in från portalen idag.

## Verifiering

```powershell
dotnet run --project tests/Taxora.RuleChecks
node scripts/check-portal-languages.mjs
npm run build
```

Funktionella kontroller:

- Välj Åkarnet och Novacab – endast preferensen sparas.
- Se att ingen av dem kan markeras som ansluten genom radioknappen.
- På oanslutet konto är både `Anslut till Åkarnet` och
  `Begär Åkarnet-underlag` inaktiva.
- Ett direkt POST till rapport-API:t utan serververifierad session
  måste returnera 409. Ett direkt POST till förberedande Åkarnet-API
  måste returnera 503 och lämna databasen oförändrad.
- Vid riktig verifierad anslutning i framtiden ska status och
  rapportåtkomst låsas till samma externa identitet.
