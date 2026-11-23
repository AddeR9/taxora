# Taxora Railway – första driftsättningsunderlag

## Status / avgränsning
Den här branchen gör det möjligt att bygga React + ASP.NET Core som **en enda Railway-webbtjänst** med samma origin för cookies, antiforgery och API. Detta är **inte en färdig lansering**. Verifiera bygg, runtime och säkerhet före kundtester. Ingen produktion är skapad genom denna branch.

**Kritiskt:** `LocalAkarnetBridge` är explicit `Development`/lokal Windows-only och `LocalAkarnetSessionVault` vägrar körning utanför Development. Åkarnet-hämtning fungerar därför INTE i Railway med nuvarande kod. Bygg en separat säker cloud-worker, sessionlagring och jobbkörning innan ni lovar automatisk rapporthämtning i Private Beta. Ändra aldrig ASPNETCORE_ENVIRONMENT till Development i molnet som workaround.

## Miljöer
- Railway staging: egen webbtjänst och egen PostgreSQL, branch `develop`.
- Railway production: egen webbtjänst och egen PostgreSQL, release från granskad `main`.
- Samma Dockerfile för båda, aldrig samma databas, autentiseringsnycklar, inloggningskonton eller bokföringsfiler.
- För denna första PR: bygg och testa på feature branch, mergas eventuellt till `develop` efter test. Ingen automatisk merge till `main`.

## Railway-webbtjänst
- Lägg till GitHub-repository och välj Dockerfile i projektets rot.
- Koppla HTTPS-domän först efter fungerande deployment.
- Health check: `/api/health` (endast processkontroll, ingen databas- eller e-postkontroll).
- Railway tillhandahåller `PORT`; image lyssnar på den porten.
- Verifiera Railway reverse-proxy/Forwarded Headers-konfiguration och tillit till proxy innan OAuth, secure cookies och HSTS används bakom TLS-terminering.
- Välj EU-region och kontrollera var all data och leverantörens underbiträden lagras.
- Lägg in resursgränser, kostnadsvarningar och loggövervakning.

## Databas
- Skapa Railway PostgreSQL per miljö, privat anslutning.
- `ConnectionStrings__TaxoraDb` = rätt miljös privata PostgreSQL-connection string (ingen localhost).
- Skapa backup och testa återställning innan riktiga kunduppgifter används.
- EF Core kör INTE migrationer automatiskt i Production. Kör en godkänd migration separat med full backup och kontrollerad change-process innan API startas. Blanda aldrig historiska SQL-upgrade scripts med EF-migrations.
- Använd minst-privilegierad appdatabasanvändare, särskild migration-användare om möjligt.

## Hemligheter / e-post
Ange genom Railways skyddade variabler, aldrig i Git:
- `ConnectionStrings__TaxoraDb`
- `Frontend__BaseUrl=https://app.taxora.se` (eller stagingadress i staging)
- `Otp__HmacSecret`: permanent, slumpad, minst 32 byte, separat per miljö
- `Resend__ApiKey`
- `Resend__From=Taxora <login@taxora.se>` efter verifierad avsändardomän hos Resend
- `Google__ClientId` / `Google__ClientSecret` om Google-inloggning används
- `DataProtection__KeysPath`: säker persistent nyckelkatalog med separat krypterat lagringsskydd, backup och minsta möjliga filbehörighet; en Railway-containerdisk utan persistent volume räcker inte

Resend HTTPS API för engångskoder finns redan i `api/Taxora.Api/Email/EmailSender.cs`. Byråinbjudningar använder sin befintliga implementering. Inventera faktiska avsändare, returhantering, utgångstider och loggar före release. Generella notiser och köade utskick är INTE klara av enbart denna driftsättning.

## Filer och sessioner
- Lagra Excelrapporter i privat objektlagring med åtkomstkontroll per organisation, kryptering, backup/retention och auditlogg. Använd inte containerns tillfälliga disk som permanent arkiv.
- Åkarnet-sessioner får inte läggas i databas i klartext eller kopieras från lokala utvecklingsfiler. Designa cloud-vault och återanslutningsflöde.
- Kontrollera GDPR/biträdesavtal och radering/retention innan pilot.

## Före pilot – blockerande tester
1. `docker build -t taxora:railway .` och smoke-test `/api/health`, frontends routes `/portal`, cookies/CSRF.
2. Railway staging PostgreSQL: explicit migration, backup/restore, restart med bibehållen DataProtection key.
3. Resend: riktig domänverifiering, test av inloggningskod och inbjudan; misslyckade leveranser får tydliga fel.
4. Säkerhetsgranska byrå/företagsbehörigheter och inbjudningar, och rate limits bakom proxy.
5. Cloud-worker och filarkiv måste finnas och testas för att kunna erbjuda Åkarnet-hämtning.
6. Deployment av endast granskad release; verifiera rollback och larm.

## Särskild varning
Ta inte bort eller migrera den lokala utvecklingsdatabasen för att skapa Railway-instansen. Skapa ny tom stagingdatabas och följ versionshanterade migrationer. Några produktionsresurser, domänposter eller Resend-hemligheter är ännu inte skapade.
