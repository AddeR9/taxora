# Taxora – 12 avslutade månader, omhämtning och återanslutning

Det här är ett **steg i backend och gränssnittet**, inte en färdig driftssatt
Åkarnet-hämtmotor. Kundens val sparas nu i PostgreSQL. Den separata lokala
Playwright-piloten i PR #2 har ännu **ingen serverconnector** som läser kön,
återanvänder säkra sessioner eller rapporterar godkända underlag tillbaka.

## Beslutade regler

- Kundens manuella val: **de senaste 12 avslutade kalendermånaderna** i
  `Europe/Stockholm`, inklusive senast avslutade månad.
- Exempel **20 nov 2026**: nov 2025 – okt 2026. Okt 2026 betyder intervallet
  `2026-10-01 00:00 <= t < 2026-11-01 00:00` i svensk lokal tid.
- Ny framtida/aktiv månad och äldre än 12 månader nekas på **servern**.
- Beställningen tillhör den autentiserade Taxora-användaren; klienten får
  inte skicka `UserId`, extern Åkarnet-identitet eller annan kunds uppgifter.
- En `ReportSyncJob` per konto/källa/period; databasen har unikt index.
  Om klienten skickar samma beställning igen medan den är köad uppstår
  **ingen ny parallell körning**.
- En redan färdig `MonthlyReport` ligger kvar även om kunden begär omhämtning
  av perioden; det nya jobbet kan köras utan att radera förra underlaget.
- Vid utgången session ska varje jobb behålla **sin ursprungliga månad** och
  vänta i `reauth_required`, även om den passerar 12-månadersgränsen.
- När den **betrodda serverconnectorn** har autentiserat samma Åkarnet-identitet
  ska den anropa `ReportSyncQueue.ResumeAfterVerifiedReauthenticationAsync`.
  Då återgår *alla* väntande perioder i kronologisk ordning till `queued`.
  Inget API för att låtsas återansluta har exponerats för webbläsaren.
- Månadsschemaläggaren körs regelbundet och registrerar **föregående månad från
  den 2:a** för konton som redan är serververifierat bundna. Den **hämtar
  inte Excel själv** i denna PR.
- En rapport får status `completed_empty` **endast efter verklig kontroll
  av Åkarnets data**, inte automatiskt när en nedladdning uteblir.

## Ändringar i databasen

Ny tabell `ReportSyncJobs` separerar köstatus och hämtningsförsök från den
redan befintliga tabellen `MonthlyReports`. Fält inkluderar användare,
leverantör, period, status, begärans ursprung, tidpunkter, antal försök och
begränsad felkod. Ingen e-post eller cookie lagras i tabellen.

**För existerande utvecklingsdatabas behövs en explicit engångsuppgradering.**
`EnsureCreatedAsync` i nuvarande `main`/portal-branch migrerar *inte* nya
tabeller. Ta en databasbackup och kontrollera vilken PostgreSQL-container och
port som din API-connectionstring faktiskt använder innan SQL körs.

```powershell
# Från projektets rot, efter verifierad backup och rätt databas:
Get-Content sql/upgrade-v4-to-v5-report-sync.sql -Raw |
  docker compose exec -T postgres psql -v ON_ERROR_STOP=1 -U taxora -d taxora
```

Kör **inte** kommandot blint om din databas ligger i en annan container än
den från aktuell `docker compose`. Inga `down -v`-kommandon behövs.

Ett separat, redan öppet arbete (PR #1) inför EF Core-migreringar.
Innan dessa grenar slås ihop ska den nya kötabellen ingå i den riktiga
EF Core-migrationskedjan och snapshots genereras/testas via `dotnet ef`.
Den här PR:en ändrar inte PR #1 i smyg.

## API

- `GET /api/account/reports/requests` listar egna hämtningsjobb.
- `POST /api/account/reports/requests` med
  `{"period":"2026-10"}` köar eller returnerar en befintlig begäran.
  Kräver Taxora-inloggning, anti-CSRF och servervaliderat 12-månadersfönster.
- `GET /api/account/reports` är oförändrad och visar riktiga rapportposter.

## Statusar

| Jobbstatus | Betydelse |
| --- | --- |
| `awaiting_connection` | Kontot är inte serververifierat anslutet |
| `reauth_required` | Samma bundna konto måste autentiseras igen |
| `queued` | Väntar på separat Åkarnet-arbetare |
| `running` | En framtida arbetare har tagit jobbet |
| `failed` | Tekniskt fel; kan beställas igen |
| `completed` | En framtida arbetare har verifierat och registrerat rapporten |
| `completed_empty` | En framtida arbetare har verifierat noll körpass |

**Viktigt:** I denna PR finns ingen arbetare som sätter `running`,
`completed` eller `completed_empty` efter Playwright.
Därför är statusar som går att se idag köade/väntande, inte falskt färdiga.

## Testa

```powershell
npm ci
npm run build
dotnet build api/Taxora.Api
dotnet run --project tests/Taxora.RuleChecks
```

Efter SQL-uppgraderingen: starta Taxora som vanligt, logga in i kundportalen,
välj en äldre månad och klicka `Begär underlag`. Uppdatera sidan för att
kontrollera att samma köstatus finns kvar. Prova en ogiltig/för gammal månad
via API i utvecklingsmiljön: den ska nekas med 400 även om formuläret ändras.

## Kvar innan riktig automatisering

En serverkontrollerad connector måste:

1. Hämtar lediga jobb atomärt med en lease/låsning, så två workers aldrig
   exporterar samma period samtidigt; ordnar flera eftersläpande perioder äldst först.
2. Använder Åkarnets **Tidsintervall** för historiska perioder (knappen
   *Förra månaden* är inte tillräcklig), verifierar sidans period och export.
3. Jämför den autentiserade Åkarnet-adressen med organisationens
   **serverbundna** identitet och begär återinloggning vid utgången session.
4. Validerar faktisk Excel-data och hanterar även verifierat tomma månader.
5. Lagrar dokument säkert, markerar `MonthlyReport` med rätt status,
   uppdaterar jobbet i transaktion och gör färdig rapport tillgänglig
   för en aktiv, behörig redovisningsbyrå.

Detta är avsiktligt separata steg från UI + kö, för att undvika att
prototypens lokala kontobindningsfil betraktas som produktionssäker.
