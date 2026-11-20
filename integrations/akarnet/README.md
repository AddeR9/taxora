# Åkarnet – lokal Playwright-pilot

**Mål:** Bevisa att vi kan fånga **en riktig exportfil för en månad** med
Playwright, innan vi bygger en fleranvändarintegration och börjar lagra
rapportmetadata i Taxoras PostgreSQL-databas.

Detta är **inte** en färdig, automatisk Åkarnet-integration:
- Du loggar in **själv** i ett separat Chrome-fönster.
- Du väljer **själv** månad/rapport och klickar på export i Åkarnet.
- Playwright läser den synliga rubriken **Inloggad som:** efter inloggning,\n  binder första e-postadressen **lokalt**, och fångar sedan rapportnedladdningen.\n  Om en annan e-postadress visas stoppas fortsatt hämtning.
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

## Lokal kontobindning i piloten

Vid första lyckade Åkarnet-inloggningen letar piloten efter just texten
`Inloggad som: e-postadress` på den visade Åkarnet-sidan. Den första
identifierade adressen knyts till **en lokal testbindning** i
`.local/akarnet/account-binding.json`. Adressen lagras **inte i klartext**
i bindningsfilen; filen innehåller en saltad, beräknad verifierare.

Vid senare start måste den inloggade adressen matcha den redan bundna.
Om den skiljer sig stoppas nedladdningarna. Om texten saknas på den sida
som initierar en nedladdning **sparas ingen rapport**. Det är en avsiktlig
säkerhetsspärr: det går inte att gissa vilket konto som används.

*Det här är fortfarande en lokal demo, inte ett produktionssäkert
behörighets- eller betalningsskydd.* En lokal fil kan raderas eller
manipuleras. För skarp Taxora behövs en serverkontrollerad koppling till
företagets `ProviderConnection`, och identiteten måste verifieras med
en färsk autentiserad begäran till Åkarnet innan import. Vi har ännu
inte inspekterat sidans verkliga DOM eller provkört ett riktigt exportflöde,
så textavläsningen kan behöva justeras.

Byt inte manuellt bindningsfil för att använda piloten för andra
Åkarnet-konton. Den här piloten är för **ett testkonto på en dator**.
Kontobyte för en riktig Taxora-kund ska hanteras genom en separat,
behörighetskontrollerad process.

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
- Nedladdningen måste startas på en HTTPS-sida under Åkarnet och sidans\n  autentiserade e-postadress måste matcha den bundna identiteten.\n- Endast nedladdningar från Åkarnets HTTPS-sidor i utvalda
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
