# Skalbar integrationsmodell – förslag, inte implementerad databas

Den befintliga v4-modellen har `AkarnetConnection`, `MonthlyReport`
och `ReportNotice`. Den nya lokala Playwright-piloten förändrar **inte**
dessa tabeller, och deklarerar **inte** ett Åkarnet-konto som verifierat.

När vi har en verklig, granskad exportfil bör nästa migrations-PR
introducera en leverantörsoberoende struktur:

| Objekt | Ansvar |
| --- | --- |
| `ProviderConnection` | Taxora-användare, leverantör (Åkarnet/Uber/Bolt), verifierad extern kontonyckel, status |
| `ConnectionSession` | Referens till skyddade sessionsuppgifter, senaste lyckade kontroll och eventuell utgångstid |
| `SyncRun` | Varje importförsök: period, start/slut, resultat och felkod |
| `SourceDocument` | Rapporter med ägare, leverantör, period, hash, filtyp och säker lagringsreferens |
| `DocumentVersion` | Ny filversion när rapporten hämtas på nytt, utan att förstöra tidigare version |
| `AgencyClientLink` | Befintlig godkänd rättighet; byrån får endast läsa kundens dokument vid aktiv koppling |

**Viktiga invariants:**
- Extern kontonyckel fastställs av betrodd serverconnector, aldrig direkt av frontend.
- Importer måste vara idempotenta per användare/källa/period + filhash.
- Sessionshemligheter hör hemma i separat krypterad lagring; databasen
  får endast en referens.
- Dokument bytes lagras utanför vanliga databastabeller med åtkomstkontroller;
  PostgreSQL behåller metadata.
- `requestedPeriod` från CLI får inte automatiskt bli bokföringsperiod:
  dokumentet ska valideras först.
- Redovisningsbyråer får inte läsa råa inloggningsuppgifter eller dokument
  utan en aktiv, autentiserad kundkoppling.

Detta är en målarkitektur för diskussion, **inte** en migrering att applicera nu.
