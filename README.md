# Taxora v4 – redovisningsbyråer och kundkoppling

## Starta Taxora med ett kommando (Windows)

Hämta branchen `feature/approved-customer-dashboard` och kör från projektets rot:

```powershell
powershell -ExecutionPolicy Bypass -File .\Start-Taxora.ps1
```

Skriptet öppnar två separata terminalfönster för **.NET API på port 5080**
och **React/Vite på port 5173**, och startar PostgreSQL via Docker Compose
**endast om port 5432 inte redan används**. Det installerar npm-beroenden
vid behov och återanvänder befintliga processer/containers där det går.

- Bara API: `powershell -ExecutionPolicy Bypass -File .\Start-Taxora.ps1 -ApiOnly`
- Egen databas eller annan port: `powershell -ExecutionPolicy Bypass -File .\Start-Taxora.ps1 -SkipDatabase`
- Testa API: `http://localhost:5080/api/health`
- Öppna kundportalen: `http://localhost:5173/portal`

**Ingen tabell migreras, ingen Docker-volym tas bort och inga
inloggningshemligheter skrivs in i skriptet.** Behåll din befintliga lokala
anslutningskonfiguration (`ConnectionStrings:TaxoraDb`) och kör eventuella
databasuppgraderingar separat efter säkerhetskopia. Om du redan har
PostgreSQL från en äldre Taxora-projektmapp på 5432 använder API:t den
databas som din lokala connection string pekar ut.


**Byggt på Taxora v3-account-bound.** Alla befintliga funktioner för Google-/e-postinloggning, en Åkarnet-koppling per användare, rapportmetadata och den godkända landningssidan finns kvar. Inga tidigare filer eller tabeller ska raderas.

## Vad som fungerar i koden

**Kundportal (Taxiföretagare)**

1. Logga in via Taxora (Google/e-postkod, samma som v3).
2. I portalen öppna **Redovisningsbyrå → För taxiföretagare**.
3. Välj en **godkänd** byrå i dropdown-listan och klicka **Skicka förfrågan**.
4. Om byrån saknas: ange redovisningsekonomens e-postadress och skicka en inbjudan. I lokal Development utan Resend loggas inbjudan av .NET-servern.
5. Förfrågan är **pending** tills mottagaren accepterar. Ingen rapportåtkomst ges under tiden.
6. Kunden kan när som helst **återkalla kopplingen**. Det tar omedelbart bort rättigheten att läsa nya rapporter via API.

**Redovisningsportal (samma inloggning)**

1. Öppna **Redovisningsbyrå → För redovisningsbyråer**.
2. Skapa byråprofil (namn + organisationsnummer). Den registreras som `pending_review`, vilket **inte** betyder att byråns identitet har verifierats.
3. Visa väntande förfrågningar från kunder. Förfrågan via katalog kan accepteras av en administratör för vald byrå. E-postinbjudan kan accepteras **endast när den inloggades verifierade e-post stämmer** med inbjudan.
4. Vid godkännande blir kopplingen `active` och redovisningsbyrån kan se kundens rapportmetadata via behörighetskontrollerade API-anrop.
5. Förfrågningar kan avböjas. Byrån kan inte läsa en kunds rapporter efter att kunden återkallat kopplingen.

### Viktiga begränsningar

- Detta är en **utvecklingsprototyp**, inte färdig SaaS. Ingen faktisk Åkarnet-hämtning eller färdig PDF/SIE4-export är implementerad i v4 (samma status som v3). Därför kan redovisningsekonomen normalt se en tom rapportlista.
- Katalogen visar **endast manuellt godkända** byråer. Registrering i sig publicerar inte byrån och organisationsnumret är **inte verifierat**.
- I första versionen får en Taxora-användare ha **en aktiv/pågående byråkoppling**. En byrå kan ha många kunder. Byråprofilen får initialt en administratör; flera anställda och en ansvarig ekonom per kund är framtida funktioner.
- För produktionsdrift behövs bland annat registreringskontroll av byrå, invitationsutgång/återförsök, leveransövervakning, auditlogg, roller för byråpersonal, GDPR/DPA, notiser och behörighetstestning. Kundens e-postadress är för närvarande etiketten i byråns lista; ett framtida kundföretagsnamn/organisationsnummer bör separeras från TaxoraUser.
- `EnsureCreated()` i prototypen **migrerar inte befintliga tabeller**; kör SQL-uppgraderingen nedan en gång. Skarp drift ska använda EF Core migrations.
- **Den låsta Taxora-designen är bevarad.** Inga förändringar i tidigare landningssida. Nya portalkomponenter använder marinblått `#0C2344`, gul `#F6C844`, ljusgrå `#F5F6F7`, vitt, utan neon eller futuristiska effekter.

## Uppgradera från v3 på Windows

1. **Stoppa Visual Studio API:t** och säkerhetskopiera utvecklingsdatabasen först, exempelvis med `pg_dump`.
2. Packa upp v4. I en PowerShell-terminal i mappen `taxora-v4-byracentral` kör:

```powershell
# Starta PostgreSQL (om inte redan igång)
docker compose up -d

# Skapa bara de nya tabellerna (bevarar tidigare data)
Get-Content sql/upgrade-v3-to-v4.sql -Raw | docker compose exec -T postgres psql -U taxora -d taxora
```

**Om v3-databasen inte har tabellerna `AkarnetConnections`, `MonthlyReports` och `ReportNotices`,** kör även `sql/upgrade-v2-to-v3.sql` från ursprungliga v3 först. Kör inte samma script blint mot skarp data.

3. Öppna `api/Taxora.Api/Taxora.Api.csproj` i Visual Studio 2022 (.NET 10 SDK krävs), eller kör API:t från terminalen:

```powershell
$env:ASPNETCORE_ENVIRONMENT="Development"
dotnet run --project api/Taxora.Api --urls http://localhost:5080
```

4. I en annan terminal i samma rotmapp:

```powershell
npm install
npm run dev
```

5. Öppna `http://localhost:5173/portal` och logga in. Använd samma Google-/Resend-inställningar som i v3; se `docs/auth-v2-readme.md`.

### Testa med två olika användare

1. **Redovisningsekonom:** logga in med `ekonom@example.test` i en separat webbläsarprofil, öppna fliken **För redovisningsbyråer**, skapa en testbyrå. (E-postkoden syns i API-konsolen vid lokal utveckling utan Resend.)
2. **Åkare:** logga in med `akare@example.test` i en annan webbläsarprofil och öppna **För taxiföretagare**. Välj **Bjud in med e-postadress** och ange `ekonom@example.test`.
3. **Redovisningsekonom:** uppdatera redovisningsfliken, acceptera inbjudan. Kunden ska nu synas under **Mina taxikunder**.
4. **Åkare:** uppdatera kundportalen, se `Ansluten`. Klicka **Återkalla åtkomst**.
5. **Redovisningsekonom:** uppdatera; kunden ska försvinna från listan och API ska inte längre returnera kundrapporter.

För att testa **dropdown-listan**: skapa testbyrån först, verifiera identiteten manuellt i din lokala testmiljö och markera den som godkänd. Hämta dess ID:

```powershell
docker compose exec postgres psql -U taxora -d taxora -c 'SELECT "Id", "Name", "DirectoryStatus" FROM "AccountingAgencies";'
```

Kör sedan i `psql`, med rätt UUID i stället för `<ID>`:

```sql
UPDATE "AccountingAgencies"
SET "DirectoryStatus" = 'approved'
WHERE "Id" = '<ID>';
```

Det här är **endast för lokal testning**, inte en ersättning för riktig företagsverifiering i produktion.

## Nya API-anrop

| Metod | Route | Behörighet |
|---|---|---|
| GET | `/api/agencies/directory` | Inloggad, godkända byråer |
| GET | `/api/account/agency` | Egen koppling |
| POST | `/api/account/agency/select` | Egen förfrågan |
| POST | `/api/account/agency/invite-email` | Egen e-postinbjudan, begränsat antal |
| POST | `/api/account/agency/revoke` | Avbryt / återkalla egen koppling |
| POST | `/api/agencies/create` | Inloggad, skapar byråprofil |
| GET | `/api/agencies/mine` | Egna byråer |
| GET | `/api/agencies/inbox` | Byråförfrågningar / egna e-postinbjudningar |
| POST | `/api/agencies/requests/{id}/accept` | Rätt byråadministratör och/eller inbjuden e-post |
| POST | `/api/agencies/requests/{id}/decline` | Samma behörighetskontroll |
| GET | `/api/agencies/clients` | Endast aktiva kunder till egen byrå |
| GET | `/api/agencies/clients/{userId}/reports` | Endast efter aktiv kundkoppling |

Alla POST-endpoints förutsätter anti-CSRF-token från `/api/auth/csrf`, som webbappen skickar automatiskt. API får inte lita på organisation/ägare-ID från klienten för rapportbehörighet.

## Projektkontroll

Syntaxkontroll av nya TypeScript/TSX-filer har gjorts. Full `npm install`, `npm run build` samt C#-kompilering med .NET 10, Postgres och integrationstest gick **inte** att slutföra i den tillgängliga miljön. Starta och verifiera lokalt innan vidareutveckling eller produktionsdrift.
