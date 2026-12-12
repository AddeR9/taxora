# Taxora · dev.taxora.se – staging med låst portaldesign

## Vad denna första leverans faktiskt är
Detta är en **frontend-förhandsvisning med påhittade data** av den godkända Taxora-kundportalen. Den är **inte** en inloggad eller databasansluten stagingversion, och den har **ingen** Åkarnet-connector i molnet.

- Build: `npm run build:staging` (Vite `staging`-läge).
- `.env.staging` innehåller endast en publik switch, inga hemligheter.
- `src/app/main.tsx` laddar `StagingPreview` i stället för den autentiserade `App` när switchen är aktiv.
- `StagingPreview` har ingen API-/nätverkskod. Redigering av fält är bara tillfällig lokal React-state.
- Den gamla portalen, Playwright, sessioner, byråbehörigheter och låsta kortkomponenter är **oförändrade**.
- `vercel.json` stödjer omladdning av Vite SPA-sidor.

## Publicera från mobilen – när Vercel är anslutet
1. Anslut Vercel till ChatGPT och auktorisera GitHub-repot `AddeR9/taxora` hos Vercel. Installation/behörigheter kräver kontoägarens åtgärd.
2. Granska och merga PR från `feature/cloud-staging-preview` till `develop` efter godkända byggtester.
3. Skapa ett **separat Vercel-projekt endast för utveckling**. Importera GitHub-repot (root `/`).
4. Sätt produktionsbranch för **detta stagingprojekt** till `develop`, framework till Vite, build command till `npm run build:staging`, output directory till `dist`. Påverka inte framtida produktionsprojekt eller `main`.
5. Aktivera **Deployment Protection → Vercel Authentication → All Deployments** (eller motsvarande tillgänglig skyddsnivå). Bekräfta från inkognitofönster att obehöriga nekas åtkomst. En `noindex`-metatagg är INTE åtkomstskydd.
6. Lägg till `dev.taxora.se` som custom domain i stagingprojektet. Använd **enbart** de DNS-poster Vercel visar för just det projektet. Ändra inte `taxora.se` eller befintlig e-posts DNS.
7. Verifiera på mobilen att Kort 1 går att redigera utan att spara till servern, att radioalternativen i Kort 2 fungerar och att de påhittade rapporterna visas. Kontrollera att inga anrop mot `/api/` eller Åkarnet sker.

Stagingdomänen är **inte publicerad** bara för att den här koden finns. Publicering kräver anslutet Vercel-konto och DNS-konfiguration.

## Nästa leverans: verklig staging-backend
Planera API-host, egen PostgreSQL **testdatabas**, säkerhetskopiering, krypteringsnycklar och separat fil-/objektlagring. Implementera cookie-auth med korrekt HTTPS, domän, CSRF, autentiserad användare och organisationsbehörighet. Inga reala kundkonton eller produktionsdata i staging.

**VIKTIGT:** Vår nuvarande `LocalAkarnetBridge` är en Windows/localhost-pilot. Den får inte bara aktiveras i en offentlig .NET-miljö. Skapa en separat kö/worker för Playwright innan verklig molnanslutning.

## Fjärrinloggning / Playwright-plan (framtida sprint)
1. Utvärdera ett molnbläsaralternativ (t.ex. Browserbase/Browserless) med interaktiv session där användaren själv loggar in. Kontrollera leverantörens avtalsvillkor, plats för data och säkerhetsmodell och Åkarnets tillåtna integration.
2. Backend utfärdar en kortlivad, ensidig handoff för ett autentiserat, behörigt åkeri. Webbklienten får aldrig Åkarnet-cookies, lagringstillstånd eller administrativ browser-API-nyckel.
3. Worker begränsar navigation till `akarnet.se`, verifierar inloggad header-e-post mot åkeriets server-HMAC och lagrar sessionen krypterat i åkeriets isolerade valv.
4. Jobbkön hanterar månadssökning med dokumenterad period, distribuerat lås/idempotens, tidsgräns, säkra återförsök, begränsad frekvens och notifiering för ny inloggning.
5. `Tidsintervall`/Telerik-verifiering och Excel-kontroll från den lokala connectorn återanvänds, medan browserstart och fil-/sessionslagring får separata säkra implementationer.
6. Slutleverans först efter riktig end-to-end-test med uttryckligt godkännande. Aldrig spara Åkarnet-lösenord.

**Ingen av dessa cloud-connectorfunktioner är implementerad av staging-preview-PR:en.**

## Varför en isolerad demo?
Om man publicerar den vanliga React-portalen utan .NET-API fungerar varken inloggning eller sparande. Att exponera riktiga inloggningsfält på en halvfärdig testdomän är missvisande. En tydlig, nätverksfri demo låter oss testa mobil layout och publiceringskedja utan den risken.

## Låst baslinje
Läs `docs/locked-customer-portal-cards.md`. En ny stagingfunktion ska inte ändra den godkända portalen utan uttrycklig begäran.
