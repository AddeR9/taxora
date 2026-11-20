# Taxora – arkitektur för flera redovisningscentraler

## Produktbeslut (20 november 2026)

**Kort 01 Konto:** Förnamn och efternamn ska kunna fyllas i och ändras.
E-post är fortfarande användarens verifierade inloggning. Google behöver
inte visas eller länkas från kontokortet, men existerande valfri Google OAuth
tas inte bort från autentiseringssystemet.

**Kort 02 Redovisningscentral:** Radioknappar väljer den källa
som användaren vill hantera: initialt Åkarnet och Novacab.
Valet sparas som en **UI-preferens**, inte som bevis för en giltig
inloggning eller rätt att hämta bokföringsdata. Taxora ska långsiktigt
kunna ha flera verkliga anslutningar per företag.

**Redovisningsbyrå:** En helt annan aktör som kunden ger tillåtelse
att läsa färdigställda underlag. Befintliga byråflöden ändras inte.

**Uber och Bolt:** Ytterligare bokföringskällor/plattformar, men
inte redovisningscentraler. De visas separat i portalen.

## Genomfört här

- Två nya, responsiva komponenter inom tidigare godkänd portal-layout:
  `AccountProfileCard.tsx` och `ReportingCenterCard.tsx`.
- `GET /api/account/profile` och `PUT /api/account/profile` med servervaliderat
  namn, inloggning och CSRF.
- `GET /api/account/reporting-centers` och
  `POST /api/account/reporting-centers/select`; valet sparas på kontot.
- Åkarnet-status hämtas **fortfarande från befintliga**
  `AkarnetConnections` och kan inte bli `Ansluten` bara för att ett radioval görs.
- Novacab visas som planerad integration; **ingen Playwright-inloggning
  eller datahämtning är implementerad**.
- Ny generisk `ReportingCenterConnections` för framtida leverantörer, unik per
  Taxora-användare + leverantör. **Ingen extern hemlighet kopieras från Åkarnet.**
- `MonthlyReports.Source` och `ReportSyncJobs.Source` finns redan,
  men historiska rapportbegäranden och schemaläggaren är ännu **Åkarnet-specifika**
  och markeras därför uttryckligen som sådana i UI:t.
- Den låsta Taxora-startsidan, logotyp och grundlayout ändras inte.

## Viktig nästa arkitekturevolution – taxiföretag som äger data

I nuläget är rapporter och anslutningar knutna till `TaxoraUser.Id`.
För en riktig multi-provider-hub behöver vi införa **företagsägarskap**
innan lansering till större åkerier:

```text
TaxoraUser -- medlemskap --> TaxiCompany (org.nr, verifierad behörighet)
                                   |
                        CompanySourceConnections
                       /       |          \
                Åkarnet     Novacab     fler källor
                       \       |          /
                        ReportSyncJobs (company, source, period)
                                   |
                        MonthlyReports (company, source, period)
                                   |
                     AgencyClientLinks --> AccountingAgency
```

Vi bör då flytta käll-anslutningar, köspecifikationer, sparade rapporter
och byråbehörighet från användarnivå till **TaxiCompany.Id** och
separera användarprofiler från ägandet av redovisningsdata.
Kopplingen till en redovisningscentral kan behöva omfatta flera fordon
och i förlängningen flera externa konton per samma central.

Detta är en rekommenderad riktning, **inte en färdig datamigrering i
den här PR:en**. Den skulle kräva försiktig backfill, företagstillhörighet
och behörighetsverifiering. Det är bättre än att riskera att koppla
historisk data till fel företag.

## SQL – EXPLICIT uppgradering

`sql/upgrade-v5-to-v6-reporting-centers.sql` lägger till tre kolumner
i `Users` och den separata provider-tabellen. Det är en additiv
PostgreSQL-uppgradering; befintliga Google-ID, sessioner, Åkarnet-kopplingar
och rapporter lämnas orörda.

**Kör inte blint mot `docker compose postgres`:** lokalt finns/har funnits
flera Taxora-databaskontainrar, och den nuvarande Compose-mappen kan
skapa en tredje tom. Identifiera först vilken databas som .NET faktiskt
ansluter till (connection string och port), och ta en backup med `pg_dump`.

När *rätt* container och databas är identifierade, exempel:

```powershell
# Byt ut containern mot den verifierade databasen:
Get-Content sql/upgrade-v5-to-v6-reporting-centers.sql -Raw |
  docker exec -i <VERIFIERAT-CONTAINERNAMN> psql -v ON_ERROR_STOP=1 -U taxora -d taxora
```

Den föregående `ReportSyncJobs`-tabellen från v5 behöver redan finnas
för föregående PR:s rapportbegäran. Inget destruktivt SQL ingår här.
EF Core-migreringar i parallell PR #1 måste samordnas innan merge.

## Checklista inför verklig Novacab-integration

1. Verifiera Novacab/Cabman Data-kontots autentisering, behörighetsmodell
   och möjliga officiella exportvägar; **inget stöd ska påstås utan test**.
2. Implementera en egen `IReportingCenterConnector` per source-ID.
   Håll externa sessioner/krypterade hemligheter server-side.
3. Låt arbetaren läsa `ReportSyncJobs.Source` och köa rätt connector,
   inklusive datumintervall och återförsök.
4. Spara källspecifika rapporter per (företag, källa, period)
   och kombinera dem först efter att förväntade underlag verifierats.
5. Gör delning med redovisningsbyrå beroende av företagets godkännande,
   inte ett godtyckligt frontend-val av redovisningscentral.
