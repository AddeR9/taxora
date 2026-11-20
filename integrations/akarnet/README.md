# Åkarnet – lokal Playwright-pilot

**Mål:** Bevisa att vi kan fånga **en riktig exportfil för en månad** med
Playwright, innan vi bygger en fleranvändarintegration och börjar lagra
rapportmetadata i Taxoras PostgreSQL-databas.

## Automatisk månadsexport i lokal pilot

`npm run auto` är standardvägen. Ingen månad väljs av företagaren.
Programmet räknar ut **senast avslutade kalendermånad i svensk tid**.
Till exempel väljer en körning den 20 november 2026 perioden
**1 oktober 00:00 – 1 november 00:00**.

När du loggat in manuellt i det nya Chrome-fönstret:

1. Piloten läser den autentiserade Åkarnet-rubriken **Inloggad som:**
   och jämför den med tidigare lokal bindning (eller skapar bindningen
   första gången).
2. Öppnar Åkarnets sida **Körpassrapport**.
3. Klickar själv **Förra månaden → Sök körpass**.
4. Avläser sidans **SAMMANSTÄLLNING** och kräver exakt rätt start- och
   slutdatum. Om sidan visar fel period eller inga träffar stoppas exporten.
5. Klickar **Exportera till Excel** och sparar filen i den lokala,
   Git-ignorerade månadsmappen.

**Viktigt:** Automatiken gäller rapportval/sökning/export **efter**
kundens manuella inloggning. Denna lokala pilot är **inte** ännu en
serverdriven månadsschemaläggare. Skarp schemaläggning, påminnelse vid
utgången session, serverbunden kontoidentitet och databasimport byggs
separat efter verifierad export. Programmet känner inte till innehållets
riktighet i Excel-filen innan den granskats.

Den manuella kontrollvägen `npm run capture -- 2026-10` finns kvar för
felsökning, men är inte den avsedda kundupplevelsen.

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
npm run auto
```

Du behöver **inte välja månad**, klicka på rapportknappar eller
exportera själv. Logga bara in i Chrome-fönstret. Kontrollera att
programmet bekräftar kontobindningen, väljer föregående månad och skriver
`Sparade ...xls` i terminalen.

Om du kör detta i november 2026 hittar du filerna under:

```text
C:\\Users\\Rashe\\repos\\taxora\\.local\\akarnet\\2026-10\\
```

`downloads.ndjson` i samma mapp innehåller bara lokal metadata:
filnamn, hash (SHA-256), storlek, när den hämtades och vilken
månad som **beräknades automatiskt**. Det är **inte ett bevis** på att filen avser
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
- Nedladdningen måste startas på en HTTPS-sida under Åkarnet och sidans
  autentiserade e-postadress måste matcha den bundna identiteten.
- Endast nedladdningar från Åkarnets HTTPS-sidor i utvalda
  dokumentformat sparas. Nedladdade filer är ändå **inte verifierade**
  och ska inte automatiskt behandlas som bokföringsunderlag.

## Nästa steg efter den första bekräftade exporten

1. Verifiera att `npm run auto` går hela vägen till en korrekt .xls-fil
   och att sidan visar exakt rätt månad.
2. Granska filformat, innehåll, belopp och eventuell avvikelse mellan
   faktisk rapportdata och förväntat bokföringsunderlag.
3. Bygg serverkontrollerad import med organisation, schemalagda jobb,
   skyddade sessioner, `SyncRun`, dokumentlager och behörighet för byrån.
4. Låt en väntande hämtning återupptas efter ny Åkarnet-inloggning.

**Kör inte rapportimport för flera Taxora-användare med denna lokala pilot.**
