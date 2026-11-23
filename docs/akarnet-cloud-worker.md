# Taxora Åkarnet: separat cloud-worker — fas 1

## Status
Denna branch är **endast runtime-grunden**, inte fungerande molnhämtning. Den ändrar inte befintlig lokal Åkarnet-hämtning, API-endpoints, databas, `develop` eller Railway-staging.

`Dockerfile.akarnet-worker` installerar Linux/Chromium och kör ett lokalt smoke-test utan externa anrop eller inloggning. **Driftsätt inte detta som en fungerande Railway-worker.** Smoke-processen avslutas medvetet efter testet.

### Testa lokalt
```sh
docker build -f Dockerfile.akarnet-worker -t taxora-akarnet-browser .
docker run --rm taxora-akarnet-browser
# förväntat: akarnet_browser_runtime_ok
```

## Granskning av nuvarande kod
- `integrations/akarnet/portal-worker.mjs` startar Playwright med `channel: 'chrome'`, och vid saknad/utgången session med `headless: false`. Det fungerar inte för interaktiv inloggning i ett huvudlöst Railway-jobb.
- `LocalAkarnetBridge` och `LocalAkarnetSessionVault` är medvetet begränsade till lokal Development. Ta aldrig bort dessa spärrar som genväg.
- Identitetsbindning baseras på Åkarnets autentiserade e-post i sidhuvudet och HMAC per organisation. **Använd inte ServiceNr som bindning**; tomma Excelrapporter kan sakna det.
- Worker-protokollet använder JSON-rader via privat stdin/stdout. `session_state` innehåller känsliga cookies och får aldrig loggas eller skickas via webbläsarklienten.

## Nästa implementationer före en riktig Railway-worker
1. **Autentisering:** definiera en säker, användarinitierad anslutning/återanslutning som kan slutföras utan lokalt Chrome-fönster. Ingen hantering av lösenord eller sessioner via klientstyrda rapportanrop. Utvärdera faktisk användbarhet med Åkarnet innan kod skrivs.
2. **Jobbmodell:** håll jobb i PostgreSQL med atomär claim, lease, heartbeat, retries, begränsad samtidighet per organisation och idempotent månadshämtning. Separera UI-skapade önskemål från privilegierad jobbkörning.
3. **Identitet:** kontrollera Åkarnets inloggade header-e-post server-side före varje import, bevara befintlig fingerprint, stoppa kontobyte och obehörig org-åtkomst.
4. **Sessionsvalv:** kryptera sessionsstate med rotationsbar nyckel i riktig persistent, åtkomstbegränsad lagring. Ingen klartext i PostgreSQL, loggar, env-variabler eller Git.
5. **Rapportfiler:** privat objektlagring i EU med organisationsgränser, hash, typ- och periodvalidering, åtkomstkontrollerad nedladdning, retention och återställning. Lagra inte rapporterna permanent i containerfilsystemet.
6. **Rapportsemantik:** verifiera tomma månader utan ServiceNr, avgränsa ettårsperioder och tillåt omsynk för endast misslyckad period.
7. **Drift:** ge arbetaren egen Railway-tjänst i Amsterdam först när den kan köra ett fullständigt end-to-end-jobb. Sätt upp hemligheter, isolerad nätverksåtkomst, loggredigering, övervakning, kostnadsgränser och integritetstester.

## Säker leveransordning
- Granska browser-runtime-bygget och smoke-testet.
- Bygg jobbkontrakt och testbar tjänst utan riktiga kundsessionsuppgifter.
- Validera autentisering med en isolerad testorganisation.
- Testa hämtning av månad med data, verifierat tom månad, timeout, avbruten hämtning, konto-mismatch och filintegritet.
- Först därefter: driftsätt worker i `taxora-staging`; separat PR och godkännande före merge till `develop`.

Det finns ingen anledning att peka befintlig Railway web/API-tjänst mot den här Dockerfilen.
