# Taxora Åkarnet: separat cloud-worker — fas 1

## Status
Denna branch innehåller en **staging-prototyp av molninloggning**, inte färdig automatisk rapporthämtning. Den lokala Åkarnet-hämtningen, `develop` och produktionsmiljön lämnas orörda. API och databas utökas additivt bakom en avstängd feature flag.

`Dockerfile.akarnet-worker` installerar Linux/Chromium och kör ett lokalt smoke-test utan externa anrop eller inloggning. Dockerfilen kör nu en privat browser-broker som en långlivad tjänst, och smoke-testet körs separat i CI. **Ge workern aldrig en publik Railway-domän.**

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

## Fas 1b – huvudlös verifiering av en redan etablerad session

- `cloud/session-identity.mjs` validerar att Playwright storageState endast innehåller Åkarnet-cookies och HTTPS-origins. Den jämför sidhuvudets autentiserade e-post med serverns HMAC-fingerprint med timing-safe jämförelse.
- `cloud/session-probe.mjs` är ett **read-only diagnostikverktyg**, inte en webbinloggning. Det tar en **redan krypterat lagrad och behörighetskontrollerat dekrypterad** session via privat stdin och förväntad fingerprint + HMAC-nyckel från en betrodd worker-miljö. Det startar huvudlös Chromium, öppnar Åkarnet och returnerar endast `verified` eller `reconnect_required`; ingen session eller e-post skrivs till stdout.
- `cloud/session-identity.test.mjs` testar tillåtna domäner, felaktiga ursprung, matchning, mismatch, tvetydig header och ServiceNr-uteslutning.
- CI i `.github/workflows/akarnet-cloud-worker-check.yml` kör enhetstester och Docker/Chromium-smoke. CI och riktig Åkarnet-session måste verifieras separat; enhetstester bevisar inte end-to-end-inloggning.

**Molninloggning för en ny kund är fortfarande inte implementerad.** Att starta ett vanligt headless-fönster på Railway ger inte kunden ett säkert sätt att logga in. Innan riktig onboarding väljer vi en säker, kortlivad användarinteraktion med server-side browser, explicit behörighet och återkallning samt skydd mot sessionsläckage. Vi ska inte efterfråga kundens Åkarnet-lösenord i Taxoras egna formulär eller flytta cookies genom React.

**Kör inte session-proben manuellt med verkliga kundcookies eller HMAC-hemligheter i terminalhistorik eller CI.** Den är ett internt byggblock, inte en färdig tjänst.

## Fas 1c – login grant (säker överlämning, ännu ingen webbinloggning)

`cloud/login-grant.mjs` är en ren, testbar byggsten för ett framtida kortlivat inloggningsflöde:
- En **redan autentiserad åkeri-admin** i Taxora får begära en servergenererad, 256-bitars engångsgrant för en bestämd organisation och användare.
- Granten lever fem minuter, kopplas strikt till organizationId och userId och lagras endast som SHA-256-hash.
- Åkarnet-sessionen och lösenord finns **aldrig i grant eller React**. Granten ersätter inte inloggning i Åkarnet.
- Konsumering **måste** ske atomärt med databasen (CAS/unik statusövergång), annars räcker inte den rena modulen för en säker server med flera instanser.
- Ingen publik API-route, ingen grantlagring och ingen browser-stream är kopplad ännu. Modulen ska **inte** användas fristående som en produktionsinloggning.

### Vald säkerhetsgräns för en framtida webbläsarbroker
1. Taxora API verifierar autentiserad användare, åkeriets `owner/admin`-roll och CSRF. API ger broker ett kortlivat grant utan att lämna ut sessionen.
2. Broker tillhandahåller en *isolerad* browser per aktiv inloggning, med server-side kontroll över åtkomst och livstid. Användarens Åkarnet-lösenord matas endast in i den isolerade Åkarnet-webbläsaren. Webbläsarströmning måste säkerhetsgranskas innan implementation/exponering.
3. Efter Åkarnets inloggning läser en betrodd serverprocess `Inloggad som:` ur den autentiserade sidan. Kontroll av samma HMAC-fingerprint och organisation görs före varje sessionslagring.
4. En särskild server-side vault sparar krypterad, filtrerad Playwright `storageState`. React ser aldrig cookies, profilfiler eller lagringsreferenser.
5. Jobbköraren laddar sessionen i headless Chromium, verifierar identiteten på nytt och kan sedan hämta och validera en månad. Avbruten/felaktig session kräver en ny, explicit reauth-grant.

**Det här återstår för riktig molninloggning:** välja/prova en säkert isolerad browser-stream-lösning, lagra grants atomärt, implementera broker och API-endpoints, hantera logout/revocation och göra pentest/behörighetstester. Vi ska inte använda ett publikt VNC/noVNC utan TLS, autentisering, isolering och tidsbegränsning.

## Fas 1d – isolerad interaktiv browser-core (ännu ingen publik anslutning)
`cloud/browser-broker.mjs` är en injicerbar server-side Playwright-adapter:
- Kräver en **betrodd, atomär** `redeemGrant`-callback före webbläsarstart. Modulen implementerar **inte** PostgreSQL-CAS/roller/CSRF; dessa måste kontrolleras av ett framtida autentiserat API.
- Isolerar browser-context per påbörjad inloggning. Max två samtidiga sessioner per instans, max en per organisation **inom instansen**; tvärinstans-lås måste lösas separat.
- Endast `https://akarnet.se` och dess subdomäner tillåts som navigering och nätverksanrop. Eventuella externa identitetsleverantörer blockeras tills de säkerhetsgranskats.
- Begränsade mus-, tangent- och skärmbildskommandon. Skärmbild får bara vidarebefordras genom **separat autentiserad och TLS-skyddad** transport utan loggning eller cachning. Den transporten har **inte** implementerats.
- Tidsgräns 10 min absolut / 2 min inaktivitet med automatisk browser-stängning. Avslut eller felaktig identitet rensar browsern. `finish()` kontrollerar Åkarnets `Inloggad som:` och anropar en **betrodd serverfunktion** som godkänner bindningen före krypterad sessionslagring. Ingen cookie eller e-post returneras till React.
- Inskrivna tecken passerar browser-processen (även lösenord) transient för användarens egen Åkarnet-inloggning; ingen funktion får logga eller spara dem. Detta kräver säkerhetsgranskning av transport och infrastruktur före verkliga konton.

**Inte lanseringsbart:** Det finns inget web-API, ingen WSS/HTTPS-ström, inga sessionsgrants i PostgreSQL, ingen färdig krypterad moln-vault och ingen användarvy för första inloggningen. Tester använder en *fake browser* och kan inte bevisa att Åkarnets verkliga login fungerar. Bygg och testa gateway/transport samt sessionskryptering innan broker körs i Railway.

## Fas 1e – autentiserat API + atomär PostgreSQL-redeem (feature flag av)
`api/Taxora.Api/Connections/AkarnetCloudLoginEndpoints.cs` tillför en backend-grund:
- `POST /api/account/akarnet/cloud-login/start` kräver Taxora-cookie, giltig CSRF, exakt ett åkerimedlemskap med `owner/admin` och vald redovisningscentral Åkarnet. Den skapar ett slumpat femminuters-grant, lagrar endast hash och markerar äldre väntande grants för samma organisation som återkallade.
- `POST /api/account/akarnet/cloud-login/redeem` kräver särskild intern `AkarnetCloud:WorkerSecret`, grant-id, org-id, user-id och grant-token. PostgreSQL `ExecuteUpdateAsync` markerar granten `consumed` atomärt endast om den fortfarande är `pending`, ej utgången och användaren fortfarande är åkeriadministratör.
- `POST /api/account/akarnet/cloud-login/revoke` låter autentiserad användare återkalla egna väntande grants med CSRF.
- `AkarnetCloud:EnableLoginGrants` är **false om den inte uttryckligen sätts till true** och kräver en separat hemlighet om minst 32 UTF-8 bytes. Lämna den av i Railway.
- `20261123213000_AkarnetCloudLoginGrants` är en additiv EF Core-migration som behöver review, backup och explicit applicering innan flaggan kan aktiveras. Den migrerar **inte** automatiskt i Production.

**Viktiga kvarvarande spärrar:** Stöd för exakt-ett-åkeri är medvetet konservativt. Rättigheter i framtida multi-organization-flöden behöver explicit val. E-postadress för Åkarnet väljs aldrig av klienten. Det finns fortfarande ingen React-vy, säkert browser-WSS/HTTPS-transportlager eller worker-vault. Även om granten kan utfärdas är status `broker_not_connected` för att inte påstå att en browser är klar. `redeem` bör dessutom begränsas till Railways privata nät och stark worker-auth; enbart hemlig header är inte fullständig defence-in-depth. Inga riktiga Åkarnet-konton får anslutas med denna byggsten ännu.

**Kontrollera innan merge:** `dotnet build`, `dotnet ef migrations has-pending-model-changes`, test mot isolerad PostgreSQL, simultana redeem-anrop och CSRF/rolltester. Snapshot har uppdaterats för migrationen men behöver valideras med EF CLI och CI innan release.

## Fas 2 – inkopplad portalkedja (staging-gate)
Denna branch innehåller nu:
- `src/AkarnetCloudLogin.tsx`: fjärrvisning av den serverhostade Åkarnet-webbläsaren med begränsade mus-/tangentbordsåtgärder. Ingen cookie eller sparad Åkarnet-session skickas till React. Kundens knapp väljer molnläget endast när funktionen är aktiv; lokal Development-brygga fungerar fortfarande.
- `AkarnetCloudLoginEndpoints` och `AkarnetCloudBrowserEndpoints`: cookie+CSRF+åkeri-admin, engångsgrant som förbrukas atomärt i PostgreSQL; proxy för skärmbilder och handlingar, worker-only identitetsverifiering via autentiserad header och HMAC, samt verifierad sessionsstatus.
- `cloud/broker-service.mjs`: privat HTTP-tjänst som endast godtar API:ts hemliga serverheader. **Ingen offentlig domän**. Hälsokontroll på `/health`, browser-sessioner max tio minuter, säkraste begränsade Åkarnet-nätverksallowlist.
- `cloud/encrypted-session-vault.mjs`: AES-256-GCM per organisation med autentiserad AAD och filpersistens i monterad EU-volym; återkallelse och felnyckel stoppar läsning.
- En explicit `--migrate-only`-startmöjlighet för en *separat, tillfällig staging-migrationstjänst*. Detta utlöser aldrig automatisk migrering vid normal API-start.

### Railway staging – krävs före aktivering
1. Grön CI för React, .NET, Playwright Docker, komplett EF-migration mot tom test-Postgres.
2. Staging API och worker körs i `ams`; worker har *ingen* publik domän och privat endpoint `http://taxora-akarnet-worker.railway.internal:8080`.
3. Engångsmigration mot **rätt isolerad stagingdatabas**. Verifiera logg och ta därefter bort den tillfälliga migreringstjänsten.
4. API-miljövariabler `AkarnetCloud__BrokerPrivateUrl`, `AkarnetCloud__WorkerSecret`, `Akarnet__IdentityHmacKey`; worker `AKARNET_WORKER_SECRET`, `TAXORA_API_PRIVATE_URL`, `AKARNET_SESSION_KEY`, `AKARNET_SESSION_DIR`. Hemligheter får bara finnas i Railway (inte i Git, loggar eller webbklient).
5. **Sätt `AkarnetCloud__EnableLoginGrants=false` till dess att ovan är verifierat.** Slå endast på för en isolerad testorganisation under övervakning.
6. Testa fysisk Åkarnet-inloggning i headless Chromium (eventuella IdP-domäner blockeras tills de granskats), fel konto, timeout, återstart, rollback, skärmbildssekretess, loggredigering och sessionspersistens.
7. Säkerhetsgranska Chromium-sandbox, transport, lösenordshantering, backups och incident-/åtkomstlogg innan verkliga kundkonton används. För närvarande använder browser-prototypen Chromium `--no-sandbox` för Docker-kompatibilitet och är **inte godkänd för produktionslösenord**.

**Rapporter:** Automatisk månadsinsamling, verifierade tomma månader, säker Excel-objektlagring, worker-lease och åtkomstkontrollerad nedladdning i molnet är fortfarande INTE implementerade. Detta är en faktisk, men ännu ej externt verifierad, staging-prototyp för Åkarnet-INLOGGNING. Påstå inte att Taxora hämtar molnrapporter förrän dessa delar är klara och testade.

## Mobilanpassning – staging (2026-11-23)
- En anslutning som startas på en telefon med grov pekare och skärm max 700 px väljer `device: mobile`. Den privata Playwright-workern använder då `390×844` viewport med mobilrendering och touch. Desktop fortsätter med `1280×720`.
- Den mobila dialogen fyller skärmen och visar Åkarnets webbplats i stående format. Pekkoordinater mappas mot rätt viewport och svepning skickar begränsade scrollkommandon.
- Telefonens tangentbord kan **inte** öppnas genom att klicka på en JPEG-skärmbild. Stagingportalen tillhandahåller därför ett faktiskt `input type=password` som fokuseras synkront när användaren trycker på Åkarnet-bilden. Det är en *transient tangentbordsreläkomponent*: varje inmatning skickas via Taxoras autentiserade API till worker-browsern och fältet töms direkt. Vi sparar inte inmatningen i React-state eller lokalt, men tecknen passerar nödvändigtvis både Taxoras API och worker under transporten. Inga lösenord får loggas. Detta är inte samma sak som en riktig webbläsare som kör Åkarnet lokalt på användarens telefon.
- En framtida direktintegration via Åkarnets formella OAuth/OIDC-/API-stöd skulle vara att föredra om deras leverantör tillåter det. Att öppna en vanlig flik ger inte Taxora Åkarnets HttpOnly-cookies; en iframe kräver både tillåten inbäddning och löser inte sessionöverföring.
- Ett verkligt iOS-/Android-test krävs fortfarande för systemtangentbord, safe-area/viewport och MFA. Browser CI testar mobilstorlek och touch i Playwright, **inte** det lokala operativsystemets virtuella tangentbord. Tjänsten är fortsatt stagingprototyp och inte godkänd för riktiga kunduppgifter.

## Fas 3 – manuell månadsrapport i Railway (staging, bakom separat flagga)
- `AkarnetCloud:EnableReportCollection` är avstängd om inte explicit `true`. Låt flaggan vara av tills Node/.NET/React/Docker-CI är gröna och den specifika stagingmiljön är säkerhetsgranskad.
- Kundportalen skickar vald avslutad månad till `/api/account/akarnet/cloud-sync/collect`; API kontrollerar Taxora-inloggning, CSRF, exakt ett åkeri, `owner/admin`, vald redovisningscentral och existerande bundet Åkarnet-konto innan en unik `SyncRun` sparas. Andra samtidiga jobb per åkeri avvisas.
- En privat worker får ett jobbid, läser krypterad Åkarnet-session, verifierar sidhuvudets `Inloggad som:` via API:ts redan lagrade HMAC-fingerprint (aldrig ServiceNr), använder **samma** historiska månadshämtning och `Exportera till Excel` som lokalt, kontrollerar identiteten igen och sparar den nedladdade filen AES-256-GCM-krypterat på EU-volymen.
- API:t hämtar filen genom Railways interna nät, verifierar SHA-256, storlek och Excel-schemat från originalfilen, skiljer `completed_empty` från `pending_review` och uppdaterar rapportstatus först **efter** verifieringen. Tomma månader kräver original-Excel; `ServiceNumber` kan saknas och får aldrig användas som kontobindning.
- Nedladdnings- och summerings-API:n kräver organisationsbehörighet och använder ett organisations-/jobb-bundet fil-ID. Ingen lokal `.local`-sökväg exponeras.
- Worker-volymen är **inte** ett färdigt produktionsarkiv. För kunddrift återstår EU-objektlagring med backup, nyckelrotation, återställningskontroll, worker-leasing över instanser, incident-/retentionsrutiner och säker Chromium-sandbox.
- Testa en månad med data, en verifierbart tom månad, kontobyte, session som gått ut, timeout, upprepade klick och nedladdning efter worker-omstart. Enhetstester bevisar inte att Åkarnets live-export fungerar. En lyckad UI-inloggning är inte samma sak som en lyckad rapportimport.
