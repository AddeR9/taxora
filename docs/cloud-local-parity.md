# Taxora – samma molnworker lokalt som på Railway

Detta är **inte** den gamla Windows-bryggan. `compose.cloud-local.yml` kör
samma produktions-Dockerfiler som Railway, med ett separat privat nätverk:

```text
Windows → https://localhost:8443 → Caddy (lokal TLS)
                                      └─ api:8080 (React + .NET, Production)
                                          ├─ postgres:5432 (PostgreSQL 18)
                                          └─ akarnet-worker:8080 (Playwright, privat)
                                               └─ krypterade sessioner/Excel på volym
                     migrate (samma .NET-image, --migrate-only) → Postgres
```

**Skillnader mot Railway:** Caddy utfärdar lokal HTTPS i stället för Railway TLS,
Docker-DNS `api`/`akarnet-worker` ersätter `.railway.internal`, och
PostgreSQL har ingen separat hanterad Railway-backup. Annars kör API och worker
samma Dockerfiler, Production-inställning, Playwright-implementation,
CSRF/cookies, engångsgrants, konto-/organisationsbindning och molnhämtning.

## Förutsättningar

- Windows med Docker Desktop/WSL2 och Docker Compose v2, minst ~4 GB RAM ledigt till containrarna.
- Ditt lokala Git-repo. Starta inte samtidigt andra tjänster på **127.0.0.1:8443**.
- En Resend-API-nyckel med *Sending access* för taxora.se (lägg aldrig nyckeln i Git eller chatten).
- En **egen, isolerad testdatabas**, inte din tidigare Taxora-databas och **inte Railways stagingdatabas**. Ingen data kopieras eller raderas från de miljöerna.

## 1. Starta från projektroten

```powershell
cd C:\Users\Rashe\repos\taxora
git fetch origin
git switch feature/cloud-worker-local-parity
git pull --ff-only origin feature/cloud-worker-local-parity
powershell -ExecutionPolicy Bypass -File .\scripts\New-CloudLocalEnv.ps1
notepad .env.cloud-local
```

Skriv in din **egna** Resend-nyckel efter `TAXORA_LOCAL_RESEND_API_KEY=`.
Inga andra genererade värden ska ändras. Resend använder
`TAXORA_LOCAL_RESEND_FROM=Taxora <login@taxora.se>`.
Behåll `.env.cloud-local` säkert: om nyckeln `TAXORA_LOCAL_SESSION_KEY`
försvinner kan krypterade sessions- och Excel-filer inte återställas.

Starta sedan samma containrar som används för Railway-koden:

```powershell
docker compose --env-file .env.cloud-local -f compose.cloud-local.yml config --quiet
docker compose --env-file .env.cloud-local -f compose.cloud-local.yml up -d --build
docker compose --env-file .env.cloud-local -f compose.cloud-local.yml ps
```

Första bygget laddar ned .NET 10, Node 22 och Playwright Chromium. `migrate`
ska köra klart med exit code 0; `postgres`, `api`, `akarnet-worker`
och `proxy` ska köra. Kontrollera migrationer och fel:

```powershell
docker compose --env-file .env.cloud-local -f compose.cloud-local.yml logs --tail 60 migrate api akarnet-worker
```

## 2. Lokalt HTTPS-certifikat

Caddy skapar sin **egen lokala CA**; till skillnad från Railway är den inte
betrodd av Windows från början. För att Secure-cookies/CSRF och Playwright-UI
ska fungera stabilt på `https://localhost:8443` behöver du anförtro just
den här lokala CA:n. Gör endast detta på din egen utvecklingsdator:

```powershell
docker compose --env-file .env.cloud-local -f compose.cloud-local.yml cp proxy:/data/caddy/pki/authorities/local/root.crt .\taxora-cloud-local-root.crt
Import-Certificate -FilePath .\taxora-cloud-local-root.crt -CertStoreLocation Cert:\CurrentUser\Root
```

**Säkerhet:** CA-certifikatet kan utfärda certifikat för lokala testvärdnamn.
Installera endast om du själv kontrollerar denna Docker-miljö. Skydda
Caddys volym (där finns CA:ns **privata nyckel**) och lämna aldrig ut den.
Ta bort CA-certifikatet från CurrentUser Root när miljön pensioneras.
`taxora-cloud-local-root.crt` kan raderas efter import.

Öppna **https://localhost:8443**. Basic Auth:
- Användarnamn: `taxora`.
- Lösenord: värdet för `TAXORA_LOCAL_PREVIEW_PASSWORD` i
  **din lokala** `.env.cloud-local`.

Inloggning via e-post går via Resend. Den här **separata, tomma** Postgres-databasen
innehåller inte samma Taxora-användare eller Åkarnet-session som Railway.
Du kan använda samma e-postadress för att skapa ett testkonto igen, och
måste ansluta ditt Åkarnet-konto på nytt i den här miljön.

## 3. Testa hela molnkedjan

1. Logga in i Taxoras kundportal via `https://localhost:8443`.
2. Välj Åkarnet som redovisningscentral.
3. Klicka på **Anslut Åkarnet**. Den privata **Docker-workern** öppnar
   exakt samma fjärrstyrda inloggningsvy och mobilanpassade viewport som Railway.
4. Efter verifierad inloggning: välj en tidigare avslutad månad och klicka
   **Hämta**. Kontrollera status, Excelnedladdning och sammanställning.
5. Testa en månad med resor och därefter en tom månad, men **markera aldrig en
   tom månad som klar utan att den faktiska Excel-filen verifierats**.
   ServiceNr används inte som kontobindning.

Webbläsarens mobilvy kan testas med Chromes Device Mode. En riktig telefon
når inte `localhost` på din Windows-dator – denna Compose-konfiguration
binder medvetet bara till `127.0.0.1` och ska inte exponeras mot LAN utan
separat TLS-/autentiseringsarbete.

## Felsökning / stoppa utan att förlora data

```powershell
docker compose --env-file .env.cloud-local -f compose.cloud-local.yml ps
docker compose --env-file .env.cloud-local -f compose.cloud-local.yml logs -f api akarnet-worker
docker compose --env-file .env.cloud-local -f compose.cloud-local.yml down
```

`down` behåller volymerna och därmed sessionsnycklar, databas, inloggningsstatus
och krypterade rapporter. **Kör aldrig `down -v` av misstag**; det raderar
hela denna isolerade moln-testmiljö. Radera eller skapa inte om
`.env.cloud-local` om du vill kunna läsa redan sparade filer.

Den tidigare `docker-compose.yml` för lokal Development är **orörd**.
Använd `compose.cloud-local.yml` när du vill testa precis samma molnväg.
Du behöver **inte** köra `npm run dev`, `dotnet run` eller
`integrations/akarnet/portal-worker.mjs` separat.

## Säkerhetsgräns

Det här är **lokal stagingparitet**, inte säkerhetsgodkänd produktion.
Workern använder ännu Chromium `--no-sandbox`, och Excelarkivet saknar
extern backup, replikerad leasing och produktionsrutiner för nyckelrotation.
Använd testuppgifter och undvik andra kunders riktiga uppgifter tills
browser-isolering och dataskydd är granskade.
