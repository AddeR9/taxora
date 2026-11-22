# Taxora ↔ Åkarnet: lokal Windows-inloggningsbrygga (utvecklingspilot)

Denna implementation låter **Taxoras kundportal starta Playwright automatiskt
via .NET-API:t** på samma Windows-dator. Tidigare krav på PowerShell-kommandot
`npm run auto` för varje inloggning försvinner i den lokala demonstrationen.

**Detta är INTE en hostad molnintegration.** API/Node/Chrome måste köras i
samma användares interaktiva Windows-session för att Chrome ska vara synligt.
Inga konton, cookies eller rapporter skickas till en extern server.

## Flöde

1. Åkeriets administratör klickar **Anslut Åkarnet** i Taxoras kundportal.
2. Autentiserat, CSRF-skyddat `POST /api/account/akarnet/start` kontrollerar
   åkerimedlemskap och skapar en `SyncRun` för föregående avslutade månad
   enligt svensk tid. Samma åkeri kan inte ha två samtidiga hämtningar.
3. API:t startar en **lokal Node-process** som kör en isolerad Playwright-Chrome.
   Användaren loggar in manuellt på Åkarnet i det fönstret.
4. Playwright läser endast Åkarnets autentiserade rubrik
   `Inloggad som:` efter inloggningen och kontrollerar lokal bindning.
   E-post skickas **endast i det interna processröret** till API:t.
5. .NET beräknar **HMAC-SHA256 med beständig servernyckel**. Den nya
   `ProviderConnection` och äldre Åkarnet-kopplingen får ett fingerprint,
   aldrig själva e-posten. Byte av tidigare bundet konto nekas.
   API:t svarar `allow/deny` direkt till processen före export.
6. Playwright väljer **Förra månaden → Sök körpass**, kontrollerar
   den exakta sammanställningsperioden och exporterar Excel.
7. Originalfilen sparas under git-ignorerade
   `.local/akarnet/portal-import/<åkeri>/<körning>/`.
   API:t återkontrollerar filstorlek och SHA-256 och lagrar metadata i
   `SourceDocuments`, en `MonthlyReport` med `pending_review`,
   och ett slutfört `SyncRun`.
8. Chrome stängs. När Taxoras flik åter blir synlig hämtas nya statusar
   omedelbart via `visibilitychange`/`focus`, och rapporten kan
   laddas ned genom **ett behörighetskontrollerat API**.
   Automatisk fokusförflyttning till en redan öppen annan webbläsare är
   **inte garanterad av operativsystemet**.

## Förutsättningar (på DIN dator)

- **Backup av PostgreSQL innan du testar!** Den här branchen bygger ovanpå
  PR #1 (EF-migreringar), #8 (åkerier), #9 (status) och en del av PR #2.
  Development-API:t försöker annars applicera migreringar vid start.
- Node.js **22+**, Google Chrome och Docker/PostgreSQL som tidigare.
- Integrationen måste ha lokala Node-moduler: `npm install` i
  `integrations/akarnet`.
- **Beständig, hemlig HMAC-nyckel** behövs i API-konfigurationen för
  `Akarnet:IdentityHmacKey`. Lägg den aldrig i kod, GitHub eller frontend.
  API-projektet använder .NET **User Secrets**.

Exempel första gången (PowerShell):

```powershell
cd C:\Users\Rashe\repos\taxora
git fetch origin
git switch feature/akarnet-portal-bridge
git pull origin feature/akarnet-portal-bridge

cd integrations\akarnet
npm install
npm test
cd ..\..

# Generera hemligheten en gång och behåll den över API-omstarter
$secret = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
dotnet user-secrets set "Akarnet:IdentityHmacKey" "$secret" --project api\Taxora.Api
# Starta API efter DB-backup och efter att migreringskedjan granskats
dotnet run --project api\Taxora.Api --urls http://localhost:5080

# Kör frontend separat i en andra PowerShell-terminal från projektroten
npm install
npm run dev
```

Blanda inte ihop Taxora-inloggningsmejlet med Åkarnets verifierade e-post.
Båda kan vara olika. Inga externa lösenord efterfrågas av Taxora.

## Betydande begränsningar innan lansering

- **Automatisk månadssynk i molnet är ännu inte klar.** Den isolerade
  Chrome-sessionen avslutas och sparas **inte**. Inför framtida
  schemalagda jobb behövs säker server-/klientsessionshantering och
  ny autentisering vid behov.
- **Ingen äkta cross-browser redirect.** Vi stänger den lokala Chrome-
  sessionen och uppdaterar kundportalen när dess flik får fokus igen.
  Säker login-handoff i en hostad tjänst kräver en annan lösning.
- XLS/XLSX är endast kontrollerad som nedladdning från rätt
  Åkarnet-session och rätt webbvisad period. **Excel-innehållet och
  bokföringens belopp har inte validerats ännu.** Därför visas
  `pending_review` i kundportalen; ingen SIE4 genereras.
- **Verifierat tomma månader** har en egen granskad statusväg:
  Playwright väljer `Förra månaden`, utlöser en *ny* rapportförfrågan,
  kontrollerar att svar kom från Åkarnets rapportsida och att inga sökfilter
  är satta, samt ser `Inga träffar...`. Då registreras `MonthlyReport`
  och `SyncRun` med `completed_empty`, utan påhittad Excel-fil.
  Om svarsperioden, filter eller serverrespons inte går att verifiera
  stannar flödet i ett begripligt fel i stället för att markera Klar.
  Den slutliga kontrollen kräver fortfarande ett live-test mot Åkarnet.
- **Rapportöversikten** visar det innevarande kalenderåret och de två hela
  föregående åren. I november 2026: januari 2024–oktober 2026. Årsval
  ändrar **visning**, inte vilka perioder Playwright kan hämta ännu.
  Äldre faktisk hämtning via `Tidsintervall` (t.ex. 2024) behöver
  separat webbläsarvalidering av datumkontrollerna innan vi aktiverar den.
- Anslutningen gäller exakt ett åkeri per inloggad Taxora-användare
  i den här MVP:n. Fleråkerival och full multitenant-auktorisering
  byggs innan produktion.
- Lokalt filarkiv ska ersättas med skyddad server-/objektlagring,
  backup, retention och konfigurerbara rättigheter innan lansering.
- Använd aldrig `ServiceNr` för kontobindning.
- Den äldre lokala `account-binding.json` återanvänds; kasta inte
  bort den bara för att återskapa bindningen.

## Tester

CI kör .NET 10-bygge, EF-snapshot, PostgreSQL-migreringar och
fiktiva äldre kund- och byrådata, plus Node- och React-tester.
Den **verkliga klicksekvensen mot Åkarnet** måste fortfarande bekräftas
i Windows eftersom CI inte har åtkomst till ett riktigt Åkarnet-konto.

Ingen migration har körts på användarens dator från GitHub-verktygen.
