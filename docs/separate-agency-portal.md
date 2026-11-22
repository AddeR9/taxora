# Taxora – separata portaler och gemensam byråkoppling

Bas: develop. Feature branch: feature/separate-agency-portal.

## Portalernas ansvar

- /app/foretag: taxiföretagets anslutningar, månadsrapporter och byråval.
- /app/byra: byråprofil, taxikunder, inkommande förfrågningar, utgående inbjudningar och godkända kundrapporter.
- /portal: gammal länk som öppnar byråportalen om användaren har byråmedlemskap och annars företagsportalen.
- Samma användare kan frivilligt välja respektive portal; roll kontrolleras i backend, inte genom klientparameter eller e-postdomän.
- Landningssidans låsta header, hero och färgpalett är oförändrade. Byrålänken ligger i sidfoten.

## Ett gemensamt kopplingssystem

AgencyClientLinks används för båda riktningar:
- Företag till byrå: pending_agency vid val av katalogbyrå, pending_email vid e-postinbjudan. Byrån accepterar.
- Byrå till företag: pending_customer med mottagarens e-postadress, utan kund-ID eller organisations-ID. Kunden loggar in med samma verifierade e-postadress och accepterar. Först då blir länken active och får kund-/organisations-ID.
- Inbjudan ger ingen åtkomst i sig. En aktiv koppling kan återkallas direkt.
- Byråns rapportfrågor kontrollerar en aktiv länk och filtrerar efter organisation.
- Katalogstatus och kundrelation är separata: en byrå utan kataloggodkännande kan bjuda in kunder.

## Säker migrering

Migration 20261122230000_AgencyCustomerInvitations gör CustomerUserId nullable och lägger till InvitedCustomerEmailNormalized samt partiellt unikt index för pending_customer. Befintliga rapporter, sessioner, Åkarnet-bindningar och kundlänkar lämnas orörda.

## Manuell testchecklista innan merge

1. Logga in med redan registrerad byråmedlem via /portal: byråöversikt, inga Åkarnet-kort.
2. Verifiera att befintliga aktiva taxikunder och rapporter finns kvar.
3. Logga in som taxiföretagare: katalogsökning och förfrågan fungerar som tidigare.
4. Byrån bjuder in e-post till någon utan konto. Ingen aktiv rapportåtkomst uppstår.
5. Mottagaren skapar/loggar in med samma verifierade adress och accepterar; kunden dyker upp i byrån.
6. Kontrollera att annan e-postadress inte kan läsa/acceptera inbjudan.
7. Kontrollera att en kund med redan aktiv byrå inte kan acceptera en andra.
8. Återkalla kopplingen: byråns rapportfråga ska ge behörighetsfel.
9. Kontrollera att Åkarnet-hämtning och verified-empty XLS fungerar som tidigare.

CI verifierar TypeScript, .NET/EF-modell, färsk och uppgraderad PostgreSQL samt nya inbjudningsindex. Riktig e-postleverans och verkliga webbläsarflöden behöver fortfarande testas innan merge.
