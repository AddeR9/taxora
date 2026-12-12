# Taxora v2 – låst design + riktig kontoinloggning

Detta är nästa version av det tidigare godkända **Taxora React-projektet**. Startsidan, logotypen, huvudlayouten och färgpaletten är orörda. Inloggningsdialogen är utbytt mot riktig kod för **Google OAuth** och **sexsiffrig e-postkod**, plus en enkel autentiserad kundportal.

## Funktioner som faktiskt finns i koden

- Google OAuth via `Microsoft.AspNetCore.Authentication.Google` (kräver dina egna Google OAuth credentials).
- E-postkod med 10 minuters giltighet, högst fem misslyckade försök, återutgivningsspärr och grundläggande rate limiting.
- Riktiga e-postmeddelanden via Resends HTTPS API när Resend konfigureras.
- Lokal utvecklingsläge: koden skrivs **endast i Development** i API-terminalen; inget mejl skickas.
- Företagsanvändare i PostgreSQL med `UserId`, e-postadress och Googles stabila identitets-ID.
- HttpOnly-inloggningscookie, serverkontrollerat antiforgery-skydd för POST, säkert utloggningsflöde.
- Ingen automatisk kontosammanslagning baserat på e-post. Du kan logga in med e-postkod och sedan uttryckligen koppla Google till kontot.
- En portal där kunden ser sin inloggningsstatus. Företagskontroll, Åkarnet-koppling och rapporter är uttryckligen markerade **kommande**.

## Krav

- Node.js 22 eller senare
- **.NET 10 SDK**
- Docker Desktop (för den lokala PostgreSQL-databasen) eller en egen PostgreSQL-server
- Internetanslutning för `npm install`, NuGet, Google Login och riktiga e-postutskick

## 1. Starta databasen

Från projektets rot:

```bash
docker compose up -d
```

Docker Compose-filen innehåller ett **utvecklingslösenord** och binder databasen till `127.0.0.1` – använd inte samma uppgifter i produktion.

## 2. Starta ASP.NET Core API

```bash
dotnet run --project api/Taxora.Api --urls http://localhost:5080
```

Den lokala utvecklingsservern skapar tabellerna vid första körningen. Den här versionen använder EF Core `EnsureCreated` för att starta snabbt. **Byt till riktiga EF Core-migrationer före produktion**.

Prova `http://localhost:5080/api/health` och kontrollera att svaret är `{"status":"ok"}`.

## 3. Starta React

I ytterligare en terminal, från projektets rot:

```bash
npm install
npm run dev
```

Öppna **http://localhost:5173**. Vite vidarebefordrar `/api/*` till lokal .NET-server. Det är bara API:t som hanterar e-postkoder och Google-tokens.

Klicka **Logga in → Fortsätt med e-post**. I lokalt utvecklingsläge skrivs koden i **API-terminalen** när Resend inte har konfigurerats. Ange koden i webbappen för att logga in och öppna portalen. Det är ett utvecklingstest, inte ett riktigt mejlutskick.

## 4. Aktivera Google Login

1. Öppna [Google Cloud Console](https://console.cloud.google.com/apis/credentials) och skapa ett projekt, konfigurera OAuth consent screen (External om vanliga kunder ska använda det).
2. Skapa **OAuth client ID**, application type **Web application**.
3. Lägg till redirect URI **`http://localhost:5080/signin-google`** under *Authorized redirect URIs*.
4. Ange Client ID och Client Secret som miljövariabler i terminalen **innan** du startar om API:t:

**PowerShell (Windows):**

```powershell
$env:Google__ClientId="DIN_GOOGLE_CLIENT_ID"
$env:Google__ClientSecret="DIN_GOOGLE_CLIENT_SECRET"
dotnet run --project api/Taxora.Api --urls http://localhost:5080
```

**macOS/Linux:**

```bash
export Google__ClientId='DIN_GOOGLE_CLIENT_ID'
export Google__ClientSecret='DIN_GOOGLE_CLIENT_SECRET'
dotnet run --project api/Taxora.Api --urls http://localhost:5080
```

När konfigurationen finns blir Google-knappen aktiv i React. Om OAuth-appen står i testläge kan du behöva lägga till Google-kontot under *Test users*.

I produktion måste redirect URI ändras till t.ex. **`https://taxora.se/signin-google`**, och webbappen samt API:t bör ligga på samma HTTPS-origin. Skapa inte en OAuth-client secret i frontend-koden.

## 5. Aktivera riktiga e-postkoder

Skapa ett konto hos [Resend](https://resend.com). Verifiera att du får skicka från `taxora.se` genom deras DNS-inställningar. Skapa API-nyckel.

```powershell
$env:Resend__ApiKey="re_DIN_NYCKEL"
$env:Resend__From="Taxora <login@taxora.se>"
```

Starta om API:t. Först då skickas e-postkoder via Resend. Skicka **inte** ut Google-hemligheter, Resend-nyckeln eller OTP-HMAC-nyckeln till klienten.

## 6. För produktion

Den här koden är en **implementerad MVP-grund**, inte en penetrationstestad eller driftsatt autentiseringstjänst. Innan verkliga taxiföretag bjuds in:

- Driftsätt en riktig HTTPS-domän och byt `Frontend__BaseUrl` till `https://taxora.se`; konfigurera `AllowedHosts` och betrodd reverse proxy.
- Ange en permanent stark hemlighet `Otp__HmacSecret` (minst 32 byte). Förvara den i en secret manager, inte i Git.
- Använd produktions-PostgreSQL med separata credentials och EF-migrationer.
- Persistens och säkert skydd av ASP.NET Core Data Protection-nycklar (använd delat skyddat nyckellager vid flera instanser). `DataProtection__KeysPath` finns för filpersistens men kräver säkra filrättigheter och skydd i vila.
- Byt lokal IP-rate-limiting mot distribuerad rate limiting om du kör flera API-instancer; komplettera med övervakning, anti-abuse och skydd mot distribuerade attacker.
- Lägg in kontoåterställning, fullständiga flödestester och säkerhetsgranskning.
- Verifiera organisationsnummer och firmatecknings-/företagsbehörighet **innan** du ger användaren rätt till Åkarnet-rapporter.
- Dokumentera GDPR, gallring, logghantering, privacy notice och personuppgiftsbiträdesavtal där det krävs.
- Uppdatera rättsliga texter och produktpåståenden innan publik lansering.

### Viktig avgränsning

Att någon verifierat sin e-postadress eller loggat in via Google betyder **inte** att personen har rätt att läsa ett visst företags bokföringsdata eller ansluta dess Åkarnet-konto. Den kontrollen är nästa separata steg i Taxora.

### Vad har testats?

Projektets kod och mappstruktur har skapats, men den här exekveringsmiljön saknar .NET SDK och npm-paket. **Ingen verklig kompilering, Google-inloggning, Resend-leverans eller databasanslutning har körts här.** Följ stegen ovan lokalt och rätta eventuella integrationsproblem innan produktion.

## Projektstruktur

```text
src/app/App.tsx         Godkänd Taxora-startsida; login-popup ansluten
src/features/auth/AuthDialog.tsx      Google / e-postkod / felhantering
src/features/customer-portal/Portal.tsx          Skyddad enkel kundportal
src/features/auth/authApi.ts          HTTP-anrop / CSRF / session
src/app/styles.css          Originaldesign + nya isolerade auth/portal-regler
api/Taxora.Api/         Minimal ASP.NET Core 10 API
  Program.cs            Routing / cookies / Google OAuth / OTP / behörighet
  Data/TaxoraDb.cs      EF Core / PostgreSQL
  Auth/LoginSupport.cs  HMAC / användaridentitet
  Email/EmailSender.cs  Resend och lokal debug-sändare
docker-compose.yml      Lokal PostgreSQL
```

Designen är fortfarande **Taxora v1.0 LOCKED**: `#0C2344`, `#F6C844`, `#F5F6F7`, vit, enkel tvåfärgad symbol, inga neon-/sci-fi-effekter.

### API-endpoints i versionen

| Metod och sökväg | Syfte |
| --- | --- |
| `GET /api/auth/config` | Visar vilka inloggningsmetoder som är konfigurerade |
| `GET /api/auth/csrf` | Ger en antiforgery-token för POST-anrop |
| `POST /api/auth/email/start` | Begär en e-postkod |
| `POST /api/auth/email/verify` | Verifierar koden och loggar in |
| `GET /api/auth/google/start` | Startar Google OAuth-flödet |
| `GET /signin-google` | OAuth-callback som hanteras av ASP.NET Core |
| `GET /api/auth/google/complete` | Hämtar Google-identiteten och loggar in |
| `GET /api/auth/google/link` | Initierar explicit koppling av Google efter e-postinloggning |
| `GET /api/auth/google/link-complete` | Verifierar och sparar kopplingen |
| `GET /api/auth/me` | Hämtar aktuell Taxora-inloggning |
| `POST /api/auth/logout` | Loggar ut |

POST-anrop görs från frontend med `X-Taxora-CSRF`; en användare får **inte** åtkomst till företagsunderlag bara genom att ha en aktiv sessionscookie.
