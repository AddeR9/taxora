# Clean Architecture – stegvis övergång

## Etapp 1: ren domängräns

- Taxora.Domain är ett separat .NET 10-bibliotek utan externa paket eller projektreferenser. Rena dokument-, utgifts-, finansierings-, leverantörs-, matchnings- och månadsregler samt intäktsfakta flyttas oförändrade från API:t. Befintliga namespaces behålls tillfälligt för att isolera strukturell förändring från beteendeförändring.
- Taxora.Api refererar till Domain. EF-entiteter, databas, HTTP, AI, parseradaptrar och orkestrering ligger kvar där tills deras gränser extraherats. Domänen får aldrig referera tillbaka till API, EF eller infrastruktur.
- Båda befintliga konsoltestprojekten refererar till verkliga produktionsprojekt i stället för att länka enskilda källfiler. ExpenseValidationChecks kontrollerar även att centrala regler körs från domänassemblyn och saknar API/EF-beroenden. Docker kopierar Domain före restore/publish; berörda CI-pathfilter inkluderar Domain.
- Ingen ändring av ekonomiska regler, UI, HTTP-kontrakt, databas, konteringsstatus eller betalningsperioder. Befintliga säkerhets- och revisionskontroller bevaras. Importerat underlag, AI-förslag, godkänd matchning och kontering är fortsatt separata bevis, inte en journal.

## Nästa etapper (separata PR)

1. Extrahera Application-use cases kring dokument och bank; endpoints ansvarar för HTTP/behörighetsgräns, use cases för orkestrering och transaktioner. Gemensam konteringsregel för preview och godkännande först efter regressionsanalys av befintliga skillnader.
2. Separera Infrastructure för EF, filstorage, AI och externa format. Behåll en monolit och databas; undvik generiska repositories och abstraktioner utan användningsfall.
3. Modellera verifierade betalningar, beloppsfördelningar och ekonomiska händelser med tydliga invariants, källspårning och tenant-isolering. Delbetalningar och samlingsbetalningar kräver ny modell, inte bara borttagna unika index.
4. Inför kontantmetoden som domänregel med bokföringsdatum, årsskiftesundantag, korrigeringar och skydd mot dubbelräkning. Ingen gissning utifrån fakturadatum eller AI. Verifiera branschregler och moms separat.
5. Gemensam rapportgrund för månadsöversikt, moms, SIE4 och NE; feature-baserad React-struktur och delade läsmodeller. Rensa äldre Åkarnet-kod först när beroenden och historik verifierats.

## Leverans

Varje etapp ska kunna granskas och testas separat. CI ska verifiera exakt PR-commit innan staging. Ingen automatisk merge, deployment eller datamigration i denna etapp.

## Etapp 2A: första Application-use case

- Taxora.Application refererar bara till Domain. MonthlyCostOverview äger validering av år, läsgräns, månadsgruppering och revisionsbundna resultat. Domänens befintliga MonthlyCostPolicy äger fortfarande alla beloppsregler.
- API behåller behörighetskontroll och HTTP-status; EfMonthlyCostSource implementerar ett avgränsat läsinterface med samma tenantfilter, sortering och maxgräns. Ingen ny journal eller ändrad beräkning.
- Typade resultat ersätter anonyma API-objekt för just detta flöde, med oförändrade JSON-fältnamn under befintliga webbstandarder. Testar use case med falsk datakälla och fast klocka, inklusive placering, revisioner, tomma månader och övergräns.
- Docker och CI omfattar Application. Ingen migration eller UI-ändring. Övriga endpoints och Infrastructure-projektet återstår.
