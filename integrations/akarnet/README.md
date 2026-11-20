# Åkarnet – lokal Playwright-pilot

**Mål:** Bevisa att vi kan fånga **en riktig exportfil för en månad** med
Playwright, innan vi bygger en fleranvändarintegration och börjar lagra
rapportmetadata i Taxoras PostgreSQL-databas.

Detta är **inte** en färdig, automatisk Åkarnet-integration:
- Du loggar in **själv** i ett separat Chrome-fönster.
- Du väljer **själv** månad/rapport och klickar på export i Åkarnet.
- Playwright fångar **filnedladdningen**, sparar den och skriver lokal metadata.
- Inga konton markeras som `connected`, inga data skickas till Taxora API
  och redovisningsbyrån ser ännu inte filen.

Vi vet att Åkarnet använder sidor under `https://akarnet.se/UI/`, men vi har
ännu inte verifierat sidans HTML för rapportval och exportknappar. Därför har
vi **inte gissat CSS-selektorer** eller försökt kringgå inloggning.

## Starta på Windows

Du behöver Node.js 22+ och Google Chrome installerat.

Öppna PowerShell i din vanliga Taxora-mapp:

```powershell
cd C:\Users\Rashe\repos\taxora
git fetch origin
git switch feature/akarnet-playwright-pilot
cd integrations\akarnet
npm install
npm test
npm run capture -- 2026-10
```

Ersätt `2026-10` med den **månad rapporten avser**, format `ÅÅÅÅ-MM`.

Ett nytt Chrome-fönster öppnas (det använder **inte** din befintliga
inloggade Chrome-profil). Logga in på Åkarnet själv. Kontrollera att
rätt konto/företag är öppet, gå till rapporterna och välj rätt månad.
Klicka sedan på Åkarnets vanliga export-/nedladdningsknapp. Stäng
Chrome-fönstret för att avsluta piloten.

När Åkarnet skickar en riktig filnedladdning via webbläsaren
sparas rapporten under:

```text
C:\Users\Rashe\repos\taxora\.local\akarnet\2026-10\
```

`downloads.ndjson` i samma mapp innehåller bara lokal metadata:
filnamn, hash (SHA-256), storlek, när den hämtades och vilken
månad **du begärde**. Det är **inte ett bevis** på att filen avser
den månaden eller det rätta företaget – kontrollera det manuellt.
Exakt likadana filer hoppas över baserat på SHA-256.

Om inget sparas: kontrollera att Åkarnet verkligen gör en
**filnedladdning**. En rapport som bara visas som HTML eller en PDF
inline i fliken triggar inte nödvändigtvis Playwrights `download`-event.
Då behöver vi anpassa exportvägen efter det verkliga beteendet.

## Säkerhet och integritet

- Logga in manuellt; lägg **aldrig** Åkarnet-lösenord eller cookie-värden
  i kod, terminalmeddelanden eller GitHub.
- Denna pilot använder en **tillfällig, isolerad Chrome-session**, inte
  din vanliga profil. Ingen `storageState` eller cookie-fil exporteras.
- Rapporter kan innehålla person-/ekonomiuppgifter. De sparas under
  `.local/` som är Git-ignorerad. Dela inte mappen eller hela filer i
  publika ärenden.
- Kör bara mot din egen Åkarnet-inloggning där du har behörighet.
  Respektera tjänstens användarvillkor och begränsningar.
- Endast nedladdningar från Åkarnets HTTPS-sidor i utvalda
  dokumentformat sparas. Nedladdade filer är ändå **inte verifierade**
  och ska inte automatiskt behandlas som bokföringsunderlag.

## Nästa steg efter den första bekräftade exporten

1. Bekräfta filformat, innehåll och att vald period stämmer.
2. Identifiera rapportval/exportknappar på den riktiga sidan och
   automatisera just den vägen med Playwright.
3. Bygg en serverkontrollerad import med användarkoppling, sessionshantering,
   dokumentlager, `SyncRun`, dubblettskydd och rättigheter för byrån.
4. Begär ny Åkarnet-inloggning när den externa sessionen löper ut.

**Kör inte rapportimport för flera Taxora-användare med denna lokala pilot.**
