# Taxora: sparad Åkarnet-session och månadshämtning (lokal Windows-pilot)

**Varför:** Utan sessionslagring är Taxoras gröna `Ansluten` missvisande.
Den gamla Playwright-processen skapade en ny incognito-liknande session
för varje hämtning och förstörde den när Chrome stängdes.
Taxoras verkliga värde är att åkeriet ska behöva logga in så sällan som
Åkarnet faktiskt tillåter.

## Den nya separeringen

| Vad | Innebörd |
| --- | --- |
| Konto verifierat | Åkarnets autentiserade header-e-post har kontrollerats av backend och bundits till åkeriet med server-HMAC |
| Session sparad | En krypterad Playwright `storageState` finns för åkeriet på den lokala datorn |
| Session giltig | Kan bekräftas **först vid nästa verkliga Åkarnet-förfrågan**; en sparad cookie kan vara utgången |
| Rapport hämtad | Exakt månad har validerats och XLS är lagrad, eller Åkarnet har verifierat att månaden saknar körningar |
| Automatisk schemaläggning | **Inte aktiverad ännu.** Den behöver en separat säker schemaläggare/worker |

## Lokal implementation

- `LocalAkarnetSessionVault` använder ASP.NET Core Data Protection,
  krypterar ett sessionsobjekt per `OrganizationId` och skriver under
  git-ignorerade `.local/akarnet/secure-sessions`.
- Åkarnet-tokens/cookies får aldrig skickas till React, placeras i
  processkommandoraden, checkas in till Git eller loggas.
- API:t och Node kommunicerar endast via privat stdin/stdout-rör.
  Endast cookies för `akarnet.se` och dess subdomäner överförs.
- Varje gång sessionen återanvänds navigerar Playwright **headless**
  till Åkarnet, läser `Inloggad som:` och frågar backend om denna
  identitet fortfarande matchar samma åkeri. Missmatch stoppar allt.
- Giltig sparad session: ingen interaktiv Chrome, försök hämta månaden.
  Utgången/avvisad session: den sparade sessionen raderas och en
  interaktiv Chrome-inloggning öppnas automatiskt för användaren.
- Backend sparar den nya sessionen först **efter** verifierad autentisering,
  även om den valda månaden har noll körningar.
- Ett lyckat cookiesparande är aldrig bevis på att sessionen kommer
  fungera i timmar/dagar; det bestäms av Åkarnet.

## Hämtning av specifik månad

- Kunden väljer **2026, 2025 eller 2024** och klickar `Hämta` i månadsraden.
- React skickar **bara YYYY-MM** till `POST /api/account/akarnet/collect`.
- Backend kontrollerar inloggningen, antiforgery, org-administratör,
  årsfönstret (innevarande kalenderår samt två föregående hela år) och
  att månaden är avslutad enligt Europe/Stockholm.
- Playwright använder `Förra månaden` när det är lämpligt.
  För äldre perioder öppnar den `Tidsintervall` och väljer exakt
  månadens start till *nästa* månads start, till exempel:
  **mars 2024 = 2024-03-01 00:00 → 2024-04-01 00:00**.
- Datumfälten måste identifieras entydigt och kontrolleras efter ifyllning.
  Osäkert formulär => `interval_controls_not_verified`, ingen export.
  En exporterad fil markeras aldrig färdig utan rätt periodsammanställning.
- `Inga träffar...` räknas som lyckad **tom månad** bara efter en ny
  korrekt sökning utan extra filter; ingen fiktiv fil sparas.

## En månad i taget och återställning vid stopp

- Endast **en** lokal Åkarnet-hämtning kan vara aktiv. Backendens `_busy`-lås
  och databasens aktiva `SyncRun` hindrar parallella jobb.
- Medan jobbet körs visas vilken månad som hämtas. Övriga
  `Hämta`-knappar är inaktiva; tidigare underlag påverkas inte.
- Innan någon periodsökning verifierar Playwright Åkarnet-inloggningen
  genom den autentiserade sidans header-e-post. Ogiltig sparad session
  leder till en ny manuell inloggning, inte en obehörig export.
- Workern väntar högst fem minuter på manuell inloggning. Backend har
  dessutom en **övergripande gräns på åtta minuter** per jobb och
  avslutar då barnprocessen, markerar `worker_timeout` och frigör
  låset. Ett fastnat jobb ska inte blockera hämtning i 20 minuter.
- Vid API-omstart markeras gamla lokala jobb från föregående
  process som `worker_interrupted`; sparade rapporter, sessionsvalv,
  kontobindning och databasens historik behålls.
- Om en ny start ger 409 hämtar portalen om aktiv jobbstatus i stället
  för att försöka skapa ett till jobb.
- Detta gäller **lokal Windows-pilot**. Flerprocess-/SaaS-drift kräver
  ett distribuerat lås, workerövervakning och säker köhantering.

## Begränsning – test med Åkarnet krävs

Vi har **inte** bekräftat de historiska datumfältens HTML i det
verkliga Åkarnet-kontot. Därför är API/kundportal förberedd och de
automatiska testerna verifierar vår periodlogik, men t.ex. mars 2024
måste provas på användarens Windows-dator. Om `Tidsintervall`
använder andra kontrollnamn än de som nu upptäcks stoppas hämtningen
och vi justerar selektorerna efter en verklig observation – inte med
gissningar som kan hämta fel räkenskapsperiod.

Detta är **inte en molndriftlösning**: backend/Node/Chrome kör på samma
Windows-dator. För Taxora SaaS behövs auktoriserad sessionförvaring i
ett riktigt secrets-/objektlager, server/worker i isolerad miljö,
sessionsutgång/notiser, felköer och periodisk schemaläggning.
Av integritets- och säkerhetsskäl ska användarnas provider-sessioner
inte exponeras för redovisningsbyråer.

## Testa lokalt

Kontrollera **backup och git status** innan branchbyte. Använd den granskade pilotbranchen
`fix/akarnet-collect-conflict-recovery` för 409-återställning och jobbtimeout.

```powershell
cd C:\Users\Rashe\repos\taxora
git status
git fetch origin
git switch fix/akarnet-collect-conflict-recovery
git pull origin fix/akarnet-collect-conflict-recovery

cd integrations\akarnet
npm install
npm test
cd ..\..

dotnet run --project .\api\Taxora.Api --urls http://localhost:5080
```

Kör `npm run dev` i en separat terminal. Den **första** inloggningen
efter uppgraderingen skapar den nya krypterade sessionen. Tidigare
inloggningssessioner sparades inte; kontobindningen finns däremot kvar.
Kontrollera att `Session sparad` syns i portalen. Välj sedan en annan
månad och tryck `Hämta`. Om Åkarnet godtar sessionen kommer Chrome
inte att synas. Annars öppnas den för ny manuell inloggning.

Kör inte automatisk reparation av migreringar eller skapa om
PostgreSQL. Ingen ny databasmigration ingår i denna PR.
