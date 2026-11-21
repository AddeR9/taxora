# Taxora V5 — Åkeriet som domänens ägare (grund, ännu inte full portal)

**Beslut 2026-11:** Taxora byggs kring åkeriet – **enskild firma eller aktiebolag**.
Förare och taxametrar är inte kontoinnehavare och `ServiceNr` används **aldrig**
som kontobindning. Åkeriet har ett Åkarnet-konto; först när användaren loggat
in läser den betrodda connectorn `Inloggad som:` och verifierar den tidigare
bundna e-postidentiteten. Den lokala Playwright-piloten finns separat i PR #2.

## Relationer

```mermaid
erDiagram
    TaxoraUser ||--o{ OrganizationMember : har
    Organization ||--o{ OrganizationMember : administreras_av
    Organization ||--o{ ProviderConnection : ansluter
    Organization ||--o{ MonthlyReport : ager
    Organization ||--o{ AkarnetConnection : legacy_overgang
    Organization ||--o{ AgencyClientLink : valjer_byra
    AccountingAgency ||--o{ AgencyClientLink : tar_emot_kunder
    Organization ||--|| OrganizationSubscription : har
    OrganizationSubscription ||--o{ SubscriptionChange : planhistorik
    TaxoraUser ||--o{ AgencyMember : arbetar_pa
    AccountingAgency ||--o{ AgencyMember : har_personal
```

**Särskilt viktigt:** `Organization` är ett taxiåkeri; `AccountingAgency`
är en separat befintlig modell för redovisningsbyråer. Man ska **inte**
automatiskt skapa taxiåkerier åt användare som bara är redovisningsekonomer.

## Nya tabeller (faktiskt införda i denna branch)

| Tabell | Funktion |
| --- | --- |
| `Organizations` | Åkeriets ID, visningsnamn, *valfria* orgnr/bolagsform och granskningsstatus |
| `OrganizationMembers` | Många användare per åkeri; roller är förberedda, full tenant-auktorisering återstår |
| `ProviderConnections` | Framtida leverantörsneutral koppling för Åkarnet/Uber/Bolt; tom tills betrodd serverconnector införs |
| `OrganizationSubscriptions` | En gratis `launch_free`-plan per åkeri vid start |
| `SubscriptionChanges` | Planhistorik, initialt händelse `launch_grant` |

## Migrering av befintliga data

Databasen i huvudbranchen äger rapporter och kopplingar via `UserId`.
Denna PR är **additiv**:

- Behåll v4:s `Users`, `AkarnetConnections`, `MonthlyReports`,
  `AgencyClientLinks` och alla redovisningsbyråer och inbjudningar.
- För användare som har en Åkarnet-anslutning, rapport eller byrålänk som
  **kund**, skapa ett åkeri med saknade företagsuppgifter; befintlig
  `UserId` används som deterministiskt start-ID för att bevara kopplingen.
- Skapa en ägarmedlem och ett aktivt gratisabonnemang för vart och ett.
- Fyll på de valfria `OrganizationId`-kolumnerna i de tre äldre
  tabellerna så att gamla data får en organisatorisk ägare.
- Skapa **inte** åkerier åt enbart byråanställda.
- Nya taxi-kunder får samma gratismodell när de första gången begär
  Åkarnet-anslutning eller bjuder in/väljer redovisningsbyrå.
- En användare med flera åkerimedlemskap kräver **explicit val** av åkeri
  i nästa portalversion; nuvarande API ska inte slumpmässigt välja ett.

Den gamla `UserId`-ägarmodellen och v4-endpoints finns kvar under
övergången. API:ts kund- och byråbehörigheter är **ännu användarbaserade**,
inte fullt flerkundssäkra tenant-API:er. En ny leverantörskoppling skrivs
**inte** till `ProviderConnections` från klienten.

## Gratis nu — betalning senare

Ny `OrganizationSubscription`:

```text
PlanCode        = launch_free
Status          = active
BillingInterval = none
BillingProvider = NULL
CurrentPeriodEnd = NULL
```

En databasbegränsning förhindrar att `launch_free` har månatlig/kvartalsvis
debitering eller betalningsleverantörsreferenser. Det finns **ingen**
betalningsintegration, ingen kortregistrering och ingen automatisk
planändring. När betalning införs ska åkeriet aktivt godkänna byte till
betald plan, och vi behöver då även implementera betalleverantör,
betalningshändelser, prisvillkor och åtkomstregler.

## Skydd för Åkarnet-kontots e-post

- Varken `ServiceNr` eller förar-/regnummer används som bindning.
- `ProviderConnection.ExternalIdentityFingerprint` är avsedd för en
  **server-beräknad HMAC-SHA256** över verifierad Åkarnet-identitet, inte
  klartextadress, osaltad hash eller användarskickad e-post.
- HMAC-nyckeln måste ligga i skyddad separat konfiguration (ej databas,
  GitHub eller browser).
- Ingen serverconnector skriver dessa nya fält ännu: inga obekräftade
  identiteter migreras från gamla `AkarnetConnections`.

## Att göra innan skarp drift

1. Kontrollera att PR #1 för EF Core-migreringar är godkänd och fungerar
   mot befintlig utvecklingsdatabas. V5 PR:en bygger ovanpå dess branch.
2. Säkerhetskopiera aktuell PostgreSQL-databas innan uppgradering.
   Undvik `docker compose down -v` (det raderar volymerna).
3. Kör och granska EF-migreringen i utveckling, kontrollera att alla
   gamla rapporter, kunder och byråkopplingar finns kvar.
4. Bygg explicit organisationsval, tenantbaserad behörighetskontroll,
   rapportägande och serverhanterade Åkarnet-sessioner i en separat PR.
5. Bygg automatiska `SyncRun`, schemaläggning och filarkiv först efter
   att exporterad Excel har validerats. Betalningar är **inte blockerande**.

**Denna PR förändrar inte landningssidan, portalens visuella design,
Åkarnet-pilotens filer eller kundpriser.**
