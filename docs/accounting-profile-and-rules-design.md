# Företagsprofil och godkända bokföringsregler — designförslag

Status: **för beslut, ingen implementation godkänd**. Inventerat mot `develop` vid `6fc77ba791f361468db7f8ad4437ec505fbb71ab` (merge av #123). Dokumentet inför varken automatisk bokföring, nya behörigheter, nya skatteregler eller ändringar i befintliga flöden.

## 1. Mål och gränser

Taxora ska på sikt kunna behandla ett faktiskt köp direkt när klassificering, kontering, moms, avdragsrätt och övriga bokföringsförutsättningar är tillräckligt etablerade. En kostnadstyp beskriver vad som köpts, en regel beskriver hur det får behandlas och företagsprofilen beskriver de intygade förhållanden som regeln får tillämpas på. Dessa är olika saker.

* En typ får existera utan en enda regel. En rättelse, lokal typ, alias, delat mönster eller likhetspoäng ger aldrig bokföringsmandat.
* Inga beslut baserade på leverantör, banknamn, beskrivning, modellens säkerhet eller antagen yrkesmässig användning.
* Ingen moms beräknas från bruttobelopp; saknad moms är inte noll. Momsavdrag och inkomstskattemässig avdragsrätt är separata beslut.
* En regel måste vara godkänd, tillämplig, giltig och inte återkallad. Delade regler kräver dessutom uttryckligt, loggat införande för företaget.
* Den här leveransen är endast design och testplan. Ingen migration, seedning, aktivering, journaländring, automatisk bokföring eller ändring av granskning/godkännande.

## 2. Inventering av befintligt system

| Område | Befintlig kod / data | Vad som faktiskt finns och saknas |
|---|---|---|
| Företagets bokföringsprofil | `OrganizationAccountingProfile.cs`, `OrganizationAccountingProfiles.cs`, `EfOrganizationAccountingProfileStore.cs`, `OrganizationAccountingProfiles` (migration 20261213140000) | Per företag och kalenderbaserat räkenskapsår; version, Method, VatRegistration, VatPeriod, AttestedBy och AttestedAt. Save kräver Attested och ägarbehörighet, förväntat tidigare profil-ID och öppet år utan journalposter/låsta perioder; DB skyddar immutable historik. Use cases är inte kopplade till HTTP/onboarding. MethodEvidence tillför idag **bara** redovisningsmetod, bunden till kontextens företag och år. Momsregistrering/frekvens konstaterar inte avdragsrätt. |
| Gemensamma inställningar i beslutssammanställning | `GetExpenseDecisionOverview.cs`: ExpenseSetupKind.AccountingProfile, AccountingProfileMissing, BankAccountMapping | Samlar redan upp saknad profil per räkenskapsår och saknad bankkontering per bankkonto. Profilärendet uppstår idag vid saknad redovisningsmetod. `ExpenseDecisionEndpoints.cs` är en separat, läsande staging-gate. Utvidga befintlig setup, inte en parallell profil eller per-kvitto-setup. |
| Kontakt-/företagsuppgifter | `AccountProfileEndpoints.cs` / `AccountProfileCard.tsx` | Företagsnamn, organisationsnummer och kontaktuppgifter. Inte en bokföringsprofil och inte en källa till avdragsrätt. |
| Fordon | `BusinessVehicleEndpoints.cs`, `BusinessVehicle.cs`, `BusinessVehicles` | Registreringsnummer, modell, skapare/datum och Confirmed vid registrering (ägare eller admin i nuvarande endpoint). Registret verifierar identitet, **inte** ägande, innehav, taxianvändning, period eller momsstatus. Lånets koppling till fordon är inte ett sådant intyg. |
| Bankkonton | `BankImportEndpoints.cs`, `BankImportAccount.cs`, `BankLedgerMappings.cs`, `EfBankLedgerMappingStore.cs` | Kontots användare väljer business/private/mixed och bekräftar; konto kan identifieras från import. Separat ägarstyrd, immutable mappning av identifierat business-konto till 193x (en unik mappning). Bankidentitet och kontoslag visar inte att ett visst köp hör till verksamheten. |
| Inbyggda kategorier och lokala typer | `ExpenseCategoryPolicy.cs`, `ExpenseDiscovery.cs`, `ExpenseMemory.cs`, `ExpenseTypeRevisions`, `ExpenseTypeAliases`, `ReviewedExpensePatterns` | Hårdkodade kontoförslag för flera inbyggda kategorier. Biltvätt saknar konto; lokala typer innehåller namn/definition/parent/version men inga konton, moms- eller avdragspåståenden. Kategori- och aliasrättelser styr förslag. Gemensamma mönster har egen publicering och återkallelse; de har inget regelmandat. |
| Dokumentfakta | `AccountingAnalyzer.cs`, `DocumentAssessmentPolicy.cs`, `DocumentAssessment.cs` | Extraktion av bl.a. typ, datum, valuta, belopp, angiven moms och betalningsevidens. Klassificeringsstatus och AccountHint är förslag; strukturell dokumentvalidering är inte SourceVerified. Hints för unknown/complex/missing account kan ge special_classification. |
| Moms | `TaxiVatPolicy.cs`, `docs/taxi-vat-treatment.md` | TaxiVatFacts har SourceVerified, DomesticTreatmentVerified, VatEntitlementVerified, BusinessUseVerified, VehicleAssetOrRentedForTaxableActivity och TaxableTaxiRentalVerified (nullable). FromAccountHint är routing, inte bevis. Assess kräver etablerade fakta; särskilda behandlingar ligger utanför pilot. `EfCashExpenseReadinessReader.cs` skickar idag bara typ från kontohint, brutto och angiven moms — inga verifierade skattefakta. |
| Kontantmetodens readiness och behandling | `GetCashExpenseReadiness.cs`, `EfCashExpenseReadinessReader.cs`, `CashExpenseAdmissionEvidence.cs`, `CashExpenseTreatmentPolicy.cs` | Kontrollerar källrevision, betalning, period, historik och konstruerar VerifiedCashExpenseTreatmentFacts. Profilen tillför bara metodfaktum. Faktum om ordinary domestic expense, no prior recognition, payment account och deductible VAT saknas i allmänhet. Förhandsvisning är inte bokföringstillstånd; bankkopplad definitiv bokföring ligger utanför writer-piloten. |
| Skuggläge | `AutoPostingShadowPolicy.cs`, `AutoPostingShadow.cs` | Första analysen registreras utan att ändra underlag. no_account_rule bygger på AccountHint, andra skäl bygger på klassificering, befintliga granskningsskäl, momstillstånd, betalning o.s.v. Rapport jämför godkänt resultat med snapshot (inklusive ExpenseAccount) och är inte automatiseringsmandat. |

### 2.1 Manuella fakta i dag (behåll åtskilda)

* Företagsägaren kan redan spara intygad årsmetod via den interna profil-use casen ovan. Företagskontaktinformation i onboarding är en annan sak. Fordonsidentitet och bankkontoslag bekräftas via sina respektive endpoints; det är **inte** tillräckligt för att påstå moms- eller användningsfakta.
* `AccountingDocumentEndpoints.cs`: ändring av period/typ, OwnerCategoryInput (inbyggd kategori/lokal typ), ExpensePreviewInput (expense account, payment account, deductible VAT samt betalnings- och momsbekräftelse), allokeringsval och särskilda lån/leasing-bekräftelser. Detta är dokument- eller specialflödesnivå, inte generella regler.
* `AgencyDocumentEndpoints.cs`: ReviewAccountingDocument låter granskaren bekräfta/korrigera dokumenttyp, leverantör, datum, månad, valuta, brutto och moms. PostingInput begär konto, betalkonto, avdragsgill moms och bekräftelse; godkänd kontering är ett dokumentbeslut, inte en regel för nästa kund eller typ.
* `RegisterManualPayment.cs`, `ConfirmMonthlyPayments.cs`: intygad betalning med datum, belopp, dokumentrevision och allokering. `BankImportEndpoints.cs` / `SaveBankReviews.cs`: business/private/mixed där tillämpligt, kategori och företagsbelopp; granskade bankkopplingar och delbetalningar. Betalning och manuell bankgranskning är evidens för sitt eget ändamål, inte källa för de verifierade momsfakta i profilen.
* `SaveCashExpenseProposal.cs` och `BookCashExpense.cs` / `EfCashExpenseBookingStore.cs`: explicit bekräftad betalningskontering, avdragsgill moms, kontantmetod, vanlig inhemsk kostnad samt ingen tidigare redovisning. Detta är den befintliga begränsade manuella konteringsvägen; den ska inte få nya tysta standardvärden genom detta designförslag.
* Superadmin/ägare kan rätta kostnadstyp via `ExpenseDiscoveryEndpoints.cs` / `ExpenseMemory.Save`. Den återanvändbara kunskapen är observation och namn, inte skattemässigt godkänd behandling. Historiska manuella val får varken automatiskt migreras till godkända regler eller användas som intyg.

## 3. Utvidga OrganizationAccountingProfile

Fortsätt använda samma aggregat, use case, lagrade årsprofil och `ExpenseSetupKind.AccountingProfile` som enda ingång för återanvändbara företagsfakta. Profilversionen refererar till befintliga fordons- och bankkonto-ID:n inom samma organisation; skapa inte duplicerade fordons-/bankregister. Varken AI, leverantör eller automatisk dokumenträttelse får skriva intyg. Föreslagen intern modell:

| Faktagrupp | Föreslaget innehåll |
|---|---|
| Årsuppgifter | OrganizationId, FiscalYearId, ProfileVersionId, Version; redovisningsmetod, momsregistreringsstatus och momsperiod. Explicit okänt/ja/nej där relevant. |
| Momsrättsliga förhållanden | Intygad omfattning av momspliktig verksamhet/användning och eventuella begränsningar; snävt angivna villkor för vilket användningsområde ett återanvändbart intyg täcker. Blandad eller oklar verksamhet ger inte ett positivt faktum utan vidare utredning. |
| Fordon | BusinessVehicle.Id, status (okänd/ägd tillgång/hyrd/annan), intygad användning i taxitrafik/momspliktig verksamhet samt om den kvalificerande uthyrnings-/taxianvändningen faktiskt är etablerad. Separat giltighet per fordon. Registreringsnumret ensamt ger inte ett statusintyg. |
| Bank | BankImportAccount.Id, intygat kontoslag/användning och giltighet; hänvisa till befintlig BankLedgerMapping för kontonummer i huvudboken. Bankimport eller bankidentifiering kan inte skapa ett intyg. |
| Proveniens | ID för intyg och profilversion, exakt företag/år/sakobjekt, giltig från/till, AttestedBy och AttestedAt (serverklocka), evidensreferens/villkorsversion samt eventuell återkallelse. Vilken form intyget faktiskt ska ha lämnas till ägarbeslut i avsnitt 8. |

Faktum kan vara känt negativt, känt positivt eller okänt. Håll giltighetsdatum isär från tidpunkten när intyg inhämtades. Vid saknat intyg, datum utanför omfattningen, överlappande motstridiga intyg, okänd fordonsidentitet, blandad användning eller ändrad verksamhet: returnera saknat/motstridigt faktum, inte ett antagande. Äldre profilrader innehåller inte de nya intygen och ska därför läsas som okända för dessa fält. Ingen automatisk backfill till true.

Befintliga skydd för låsta perioder/journalhistorik ska bevaras. Förslag: tilläggsintyg och ändringshändelser lagras versionsvis inom samma profilmodell; en framtida ändring efter bokföring gäller bara inom godkänt framåtriktat omfång och får aldrig ändra historiskt verifierade beslut. Om befintlig årslåsning förhindrar detta krävs ett separat förslag till ändrings-/historikpolicy, inte ett kringgående av triggern.

### 3.1 Till TaxiVatFacts (gräns mellan dokument och profil)

Profilen är **enda** sanningskällan för VatEntitlementVerified, BusinessUseVerified, VehicleAssetOrRentedForTaxableActivity samt TaxableTaxiRentalVerified. Det är inte samma sak som att varje underlag från ett momsregistrerat taxiföretag får dessa värden som true. Ett explicit, relevant intyg måste täcka det verkliga köpet och den faktiska användningen på relevant datum; det dokumentbundna sammanhanget måste entydigt falla inom intygets omfång. Om det inte kan bindas utan gissning: null/undantag, och begär kompletterande intyg i profilen om lämpligt. Varken en AI-kategori eller en leverantörsfaktura bevisar användning eller rätt till avdrag. Fordonsintyg måste avse det identifierade fordonet; välj aldrig ett fordon bara för att företaget har ett taxiregister.

SourceVerified och DomesticTreatmentVerified måste komma från separat verifierad dokument-/skattebehandling knuten till samma dokumentrevision, inte från profilens allmänna intyg eller AI. Brutto och angiven moms är dokumentfakta; den verifierade momssumman måste stämma med underlaget. `TaxiVatPolicy.Assess` fortsätter ensam hantera sin etablerade faktagräns; även explicit nollmoms bevisar inte kostnadsavdrag. Inkomstskattemässig avdragsrätt avgörs självständigt genom godkänd DeductibilityRule och intygade användningsförhållanden. När underlaget inte räcker ska en begriplig avvikelse visas, inte en serie obligatoriska bekräftelseknappar på varje kvitto.

## 4. Regelobjekt — tre separata domänbeslut

Gemensamt för AccountingRule, VatRule och DeductibilityRule (förslag, inte DB-schema):

| Fält | Betydelse |
|---|---|
| RuleId, RevisionId, Version | Stabil regelidentitet och immutable revision; versionsnummer stigande inom regelidentiteten. |
| Scope, OrganizationId? | Shared eller Organization. Organization kräver ett företag; Shared har inget företag. |
| CategoryRef | Explicit diskriminerad referens: BuiltIn(categoryId) eller Local(organizationId, typeId). Delad regel får inte referera till annan organisations lokala typ. |
| ValidFrom, ValidTo | Obligatorisk start och avslut (inklusiv start, exklusivt slut), definierad tidszon/datumtyp DateOnly. Start måste vara före slut. |
| SourceText, SourceUrl | Mänskligt granskad referens till auktoritativ källa med avsnitt och källdatum. Ingen AI-genererad regel är giltig bara för att den innehåller en länk. |
| Status | Draft, Approved, Revoked; t.ex. ProposedAt/By, ApprovedAt/By, RevokedAt/By och motivering. Status härleds ur append-only händelser för respektive revision. |
| ConditionSet | Typade, validerbara förutsättningar på intyg och dokumentkontext (t.ex. redovisningsmetod, fordonsstatus, behandling). Inga leverantörs-/bank-/beskrivningsmatchare, fria körbara uttryck eller LLM-bedömningar. |
| Proveniens | Ersatt revision, beslutstid och dokumentation om införande/återkallelse. Inga innehållsändringar i ett godkänt objekt. |

Objektspecifik payload:

* **AccountingRule:** kostnadskonto i tillåten kontoplan och stödd behandling/konteringstyp. Betalkontot kommer fortfarande från säker betalningskontext/mappning, inte kostnadsregeln. Inbyggda kontohints är migrations-/granskningsunderlag för nya Drafts, inte automatiskt godkända regler.
* **VatRule:** typad behandling (t.ex. kräver dokumenterad moms och verifierad inhemsk behandling), relevanta villkor, hänvisning till assessor och regelversion. En regel kan begränsa vad som stöds; aldrig härleda ett momsbelopp från brutto eller kalla ett saknat belopp noll. Specialfall som dagens policy inte stöder returnerar utanför pilot.
* **DeductibilityRule:** egen kodad behandling för skattemässigt avdrag (tillåten, ej tillåten, villkorad, särskild bedömning). Ett uttryckligt negativt beslut är inte automatiskt en journalinstruktion; delvis/oklart avdrag eller specialfall går till undantag tills särskild hantering godkänts. Innehåller krav på intyg och tillämplighetsvillkor. Ingen beräkning eller blanketträtt från namn på typen.

### 4.1 Livscykel, delning och historik

Append-only regelinnehåll: ny revision för ändrat konto, källa, villkor eller giltighet. Draft -> Approved -> Revoked genom nya händelser; aldrig tillbaka till Draft eller återupplivning. Som i ExpenseTypeAliases och ReviewedExpensePatterns är återkallelse explicit, daterad och aktörsbunden; föreslagen strikt append-only representation bevarar händelsehistoriken i stället för att ändra regelinnehållet. Skydda med behörighets- och DB-villkor, transaktion och förväntat revisions-/version-ID. Förbjud delete/uppdatering av godkänt innehåll, dubbelt godkännande och motstridiga aktiva intervall inom samma identitet/omfång. Ingen dold fallback till en ersatt revision när ny revision återkallats, upphört eller inte godkänts.

Shared är ett erbjudet regelobjekt, inte ett automatiskt globalt beslut. Explicit adoption per OrganizationId + exakt RuleId/RevisionId med aktör, tid och giltighet; adoption och återkallelse loggas. Ny delad version kräver ny adoption; det gäller även om två företag har liknande eller identiska typenamn. Ingen kopiering av lokala beskrivningar, kunddata eller beslut. En godkänd delad regel är inte tillämplig på företaget innan adoption, och ett företagsspecifikt godkännande gäller aldrig ett annat företag. Ingen automatisk regelarv från parent, alias eller delat mönster. Ändring av alias som påverkar typed identity hanteras explicit; originalbeslut behåller exakt typ- och regelrevision.

## 5. Resolver (ren och förklarbar)

Föreslagen port i Application, selektions- och tillämplighetspolicy i Domain, persistensadapter i Infrastructure, presentation/API i Api. Återanvänd domänobjekten och befintligt tenant-/periodskydd. Resolvern har ingen AI-klient, ingen leverantörsregel och inga skrivningar.

* Input: explicit identifierad CategoryRef, OrganizationId och tillämpligt datum (samt verifierad kontext/revisionsreferenser när behandlingens villkor kräver dem). Datum får inte gissas från uppladdningsdatum eller dagens datum. Kontantmetodens befintliga behandlingskontext använder betalningsdatum och rätt räkenskapsår; om momstillämplighet eller annan regel kräver en annan tidpunkt måste den etableras separat. En enkel resolver för ett datum får inte maskera oklara eller olika tillämplighetsdatum — returnera undantag.
* Läs senaste relevanta intyg/version i samma företag och giltiga, godkända regelrevisioner för var och en av de tre regelfamiljerna med samma CategoryRef. Kontrollera återkallelser, datum, uttrycklig adoption och villkorsuppfyllelse. Kategoriidentiteten är inte verifierad bara av modellens träff; tvetydiga förslag eller okänd typ stannar som undantag.
* Matcha per familj: en tillämplig godkänd företagsspecifik regel, annars en uttryckligen adopterad delad regel, förutsatt att ingen lokal regel blockerar eller konkurrerar med den. Om flera träffar, godkända lokala/delade regler krockar, en relevant lokal regel återkallats/ersatts eller fakta inte tillåter ett entydigt val: returnera konflikt eller saknad regel. Ingen tyst prioritering mellan motstridiga regler. Föreslagen exakta-policy-fallback är konservativ och ska fastställas med designen innan implementation.
* En rule payload måste vara stödd av versionerade domänpolicyer. En regel som är tillämplig men kräver saknade fakta returnerar förutsättningsfel, inte ett konstruerat positivt resultat. Kör `TaxiVatPolicy` med verifierad kontext när belopp och moms ska bedömas; avdragsbehandlingen får inte ersätta momsbedömningen.
* Output: separat resultat för varje familj (Resolved / Missing / Conflict / NotApplicable / Unsupported), konto, momsbehandling, avdragsbehandling, maskinläsbara orsaker och svensk förklaring med exakta rule revision IDs, källreferenser, profil-/intygs-ID, tillämplighetsdatum och versionsnummer. Exempel på orsakskoder: no_account_rule, no_vat_rule, no_deductibility_rule, rule_not_approved, rule_not_effective, shared_rule_not_adopted, rule_revoked, rule_conflict, accounting_profile_missing, profile_fact_missing, document_fact_missing, unresolved_category, unsupported_treatment. En separat helhetsstatus kan vara komplett, men får aldrig fungera som bokföringstillstånd.
* Resolvern kan köras batchvis i readiness utan mutation. Exakt revisionsproveniens ska kunna sparas vid framtida beslut; en historisk utvärdering måste återge kunskap vid beslutstidpunkten, inte dagens regel. En framtida writer måste alltid återläsa och kontrollera aktuell kontext atomärt i sin egen transaktion. Den writer-ändringen ingår inte här.

## 6. Läsflöde och skuggläge

Föreslagen ordning för senare, separat godkänd implementation: utvidga årsprofil + intyg och sätt upp regelobjekt/read-only resolver; projicera saknad profil och saknade fakta via befintlig ExpenseDecisionOverview/SharedSetup (en gemensam uppgift per år eller bankkonto), håll dokumentundantag bundna till dokumentet. Ingen profil- eller regeländring inifrån analysen. Utöka inte kontantpilotens writer eller godkännandeflöde.

Begränsad skuggintegration: i `AutoPostingShadow.Record` hämta resolverns kontoresultat för dokumentets entydiga typ, organisation och etablerade tillämplighetsdatum. Ge policyutvärderingen ett separat kontoresultat så att just kontrollen `no_account_rule` kan uppfyllas av ett faktiskt godkänt, tillämpligt AccountingRule, även när den inbyggda ExpenseCategoryPolicy saknar konto. En unsupported, saknad, utgången, ej adopterad, tvetydig eller återkallad regel uppfyller inte kontrollen. Befintligt AccountHint kan behållas som legacy-underlag för tidigare kategorier under mätningen; det är **inte** ett godkänt regelobjekt i resolvern. Inga nya skuggorsaker för profil/moms/avdrag införs i detta begränsade steg.

Viktiga gränser i nuvarande kod:
* `DocumentAssessmentPolicy.ReviewIssues` kan fortfarande ge special_classification vid null konto, unknown/complex. `ClassificationState` kan vara unknown och discovery kan ge expense_type_new_category/ambiguous/insufficient_evidence. De skälen, samt alla andra befintliga skäl, lämnas oförändrade. Att no_account_rule försvinner betyder därför inte nödvändigtvis WouldPost=true. Gör inte en lokal typ till identifierad eller omklassificera/förbigå övriga grindar för att höja mätvärdet.
* `AutoPostingShadow.Record` lagrar första analysens ExpenseAccount från hint och rapporten jämför mot godkänd ExpenseAccount. Vid byte av kontokälla behöver själva account-snapshotten motsvara det konto som kontrollen faktiskt utvärderade, annars kan jämförelsen bli missvisande. Detta är en konsekvens av samma avgränsade kontokällebyte; ingen annan snapshot-/rapportlogik eller historisk rad får ändras. Om uppgiften strikt endast tillåter reason-kontrollen, lämna snapshot och redovisa begränsningen i separat beslut innan implementation.
* Det nuvarande skuggläget är endast en jämförelse av vad systemet hade gjort; en oförändrad mänsklig granskning mäter inte oberoende facit för moms eller avdragsrätt. Varken WouldPost eller resolverns Resolved är ett automatiseringsmandat. Granska mätresultat per riskklass med oberoende facit innan någon utrullning.

## 7. Testplan och acceptans innan kod och drift

Designen ska godkännas innan implementation. Följande scenarier ska sedan vara reproducerbara domäntester och PostgreSQL-integrationstester med syntetiska data:

| Test | Förväntan |
|---|---|
| Profil: saknad/okänd, fel år, fel datum, återkallad, ägare vs obehörig | Inget positivt faktum; korrekt gemensam setup. Endast relevant ägarintyg med datum och scope blir giltigt; historik oförändrad. |
| Momsregistrerad men användning okänd/mixad, fordons-ID saknas eller avser annat företag | VatEntitlementVerified/BusinessUseVerified/fordonsstatus etableras inte; undantag. AI- eller merchant-förslag kan inte ändra resultat. |
| SourceVerified saknas, moms saknas vs uttrycklig noll, konflikt i dokument eller foreign/special | TaxiVatPolicy hanterar som idag, aldrig syntetisk moms. Nollmoms resulterar inte automatiskt i kostnadsavdrag. |
| Kategori med ingen regel, bara AccountingRule eller bara VatRule | Typen finns kvar; tydlig per-familj orsak, inget komplett resultat. |
| Draft, Approved, Revoked; gränsdatum start/slut och framtida revision | Bara rätt godkänd, giltig revision tillämpas; ingen återupplivning efter återkallelse. |
| Samtidigt godkännande, stale revision, ändring i låst period, delete/update | Atomiskt avslag eller entydig revision; append-only historik och tidigare journaler skyddade. |
| Lokala typer med samma namn i två företag, alias, delad regel ej adopterad/ny version/återkallad adoption | Ingen tenantläcka, implicit regelarv eller delning. Exakt revision och tenant måste matcha. |
| Motstridiga eller överlappande regler; otillräckliga villkor; datum okänt | Resolvern avstår med konflikt/orsak och identifierar berörda revisioner; inget gissat konto. |
| Full uppsättning godkända regler + korrekt verifierad profil + dokumentkontext | Deterministiskt förklarat konto, moms- och avdragsbehandling med full proveniens. Ingen bokföringsskrivning. |
| Skugga: samma underlag med/utan tillämplig AccountingRule och null legacy-konto | Bara no_account_rule-kontrollen kan ändras via resolvern; samma andra orsaker och riskklass. Inget godkännande, gransknings- eller journalpåverkande anrop. |
| Skugga: flagga av, befintliga snapshots, konflikter, återkallad regel | Avstängd som standard. Inga historiska omräkningar och ingen automatisk omindexering/regelgenerering. |

Befintliga tester `OrganizationAccountingProfileChecks`, `ExpenseDecisionOverviewChecks`, `BankLedgerMappingChecks`, `TaxiVatPolicyChecks`, `CashExpenseTreatmentPolicyChecks`, `ExpenseDiscoveryChecks`, `ExpenseMemoryDatabaseChecks` och `AutoPostingShadowChecks` ska fortsatt gå igenom. Nya tester för resolver och intyg ska även omfatta behörighetsgränser, felaktiga/motsägande bevis och oföränderlig historik. CI:s PostgreSQL-tjänst ska vara ny vid varje körning.

## 8. Beslut som endast produktägaren får fatta

**Obesvarade — denna PR föreslår inga svar på dem.**

1. Vem får godkänna AccountingRule, VatRule och DeductibilityRule: superadmin, byrå, revisor? Vem får återkalla och vem får uttryckligen adoptera en delad godkänd regel för företaget? Krävs separata personer/mandat?
2. Hur ska företagets ägare intyga omständigheterna i profilen och hur ska intyg loggas: exakt text/gräns, beviskrav, aktörs-/versionsbindning, giltighet, återbekräftelse, återkallelse och granskningshistorik?
3. Vilken felgräns (per riskklass, inklusive moms/avdrag), vilket oberoende testunderlag och vilket mandat krävs inför eventuell automatisk bokföring? Vem fattar utrullnings-/stoppbeslut?

Därefter ska tekniska frågor om exakt giltighets- och konfliktsemantik, låsta perioder, lokal vs delad regel samt skuggrepresentation beslutas innan implementation. Ingen ny kod eller godkänd regel skapas av detta dokument.
