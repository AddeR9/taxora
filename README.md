# Taxora v4 – redovisningsbyråer och kundkoppling

> **Under utveckling – v5-domänmodell:** Åkerier (`Organization`), fleranvändarmedlemskap,
> leverantörsoberoende anslutningar och `launch_free`-abonnemang har fått en
> additiv EF-migration. Läs [v5-arkitektur och säker uppgradering](docs/v5-organization-and-billing-foundation.md).
> Observera att användargränssnittet och behörighetskontrollerna fortfarande är v4 under övergången.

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
- V4 använder versionshanterade EF Core-migrationer. Migrationen för v2–v4 är additiv och kräver backup samt kontroll av rätt databas.
- **Den låsta Taxora-designen är bevarad.** Inga förändringar i tidigare landningssida. Nya portalkomponenter använder marinblått `#0C2344`, gul `#F6C844`, ljusgrå `#F5F6F7`, vitt, utan neon eller futuristiska effekter.

## Databasmigrationer (v2/v3/v4 → versionshanterad EF Core)

**Säkerhetskopiera alltid din befintliga PostgreSQL-databas först.** Migreringen
`20261119230000_AdoptExistingTaxoraSchema` inför en EF Core-baslinje:
den skapar saknade tabeller och index med `IF NOT EXISTS` och registreras i
`__EFMigrationsHistory`. Den **tar inte bort befintliga användare, rapporter
eller byråkopplingar**. Den kontrollerar däremot **inte** att en befintlig tabell
har rätt kolumner, datatyper eller constraints. Inspektera avvikande installationer
innan du applicerar migreringen. Kör aldrig mot fel PostgreSQL-container.

1. **Stoppa Taxora-API:t i Visual Studio.**
2. Ta backup från containern som faktiskt exponerar databasen på localhost:5432.
   Exemplet nedan förutsätter containern från ditt tidigare v3-projekt:

```powershell
docker ps --format "table {{.Names}}\t{{.Ports}}"
docker exec taxora-v3-account-bound-postgres-1 pg_dump -U taxora -d taxora --file=/tmp/taxora-before-ef.sql
docker cp taxora-v3-account-bound-postgres-1:/tmp/taxora-before-ef.sql .\taxora-before-ef.sql
Get-Item .\taxora-before-ef.sql
```

3. Uppdatera projektet från GitHub och starta API:t i Development:

```powershell
$env:ASPNETCORE_ENVIRONMENT="Development"
dotnet run --project api/Taxora.Api --urls http://localhost:5080
```

Första starten i Development kör `Database.MigrateAsync()` och uppgraderar
den databas som `ConnectionStrings:TaxoraDb` pekar på. Befintlig
`__EFMigrationsHistory` gör att migreringen inte körs om vid nästa start.
**Använd inte `EnsureCreated` och kör inte de äldre SQL-skripten efter detta.**
Skripten under `sql/` finns kvar för historik/felsökning.

För produktionsmiljö körs **ingen automatisk migrering vid API-start**.
Efter backup ska en ansvarig person granska och applicera migreringar uttryckligen,
till exempel med följande kommando från projektets rot (efter att
`dotnet-ef` och .NET 10 SDK har installerats):

```powershell
dotnet ef database update --project api/Taxora.Infrastructure --startup-project api/Taxora.Api
```

För kommande modelländringar skapar vi nya EF-migrationer och kontrollerar
den genererade SQL-koden innan databasen uppdateras:

```powershell
dotnet ef migrations add BeskrivandeNamn --project api/Taxora.Infrastructure --startup-project api/Taxora.Api --output-dir Persistence/Migrations --namespace Taxora.Api.Migrations
```

### Starta webbappen

Kör `npm install` första gången och sedan `npm run dev` från projektets
rotmapp. Öppna `http://localhost:5173/portal`, och använd samma
Google-/Resend-inställningar som tidigare (se `docs/auth-v2-readme.md`).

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

Syntaxkontroll av nya TypeScript/TSX-filer har gjorts. Den nya migreringen har inte körts mot en levande PostgreSQL-databas här. C#-kompilering och integrationstester ska utföras i din lokala .NET 10-/PostgreSQL-miljö före merge eller drift. Starta och verifiera lokalt innan vidareutveckling eller produktionsdrift.
