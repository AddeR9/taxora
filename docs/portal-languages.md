# Taxora portal – svenska och engelska

Språkmenyn finns **inne i den inloggade kundportalen**, direkt till
vänster om **Logga ut / Log out**. Endast två val:

- 🇸🇪 Svenska (standard)
- 🇬🇧 English

Båda flaggknapparna har språk som skärmläsaretikett och `aria-pressed`
för aktivt språk; det aktiva valet visas med samma marinblå/gula
accent som resten av Taxora. Menyn ryms även i mobilhuvudet.

## Funktion

- React Context `src/portalI18n.tsx`: gemensamt språk för alla komponenter
  i portalen; lätt att använda utan externa npm-beroenden.
- Valet lagras lokalt i webbläsaren (`taxora.portal.language`)
  och ligger kvar vid omladdning.
- Svenska är standard om användaren aldrig valt språk eller om
  webbläsaren blockerar lagring.
- Synliga etiketter, formulärknappar, statiska informationsmeddelanden,
  rapportstatus och månadsnamn i kundportalen översätts.
- Åkarnet, Novacab, Uber, Bolt och Taxora förblir varumärkesnamn,
  och valuta förblir SEK; användarens rapportdata ändras inte.
- **Den godkända svenska landningssidan ändras inte.** Språkvalet
  är avsiktligt begränsat till den inloggade portalen.

## Gränser

API:er kan fortfarande returnera fritext på svenska, exempelvis äldre
historiska meddelanden i notisflödet, en del valideringsfel
eller byråmeddelanden. Portalens normalflöden och kontroller är
översatta men API-fritext är **inte en generell översättningstjänst**.
Inför skarp engelsk lansering behöver vi byta till stabila felkoder
/ meddelande-ID:n från API:t och lägga motsvarande översättningar
i klienten, eller göra server-sända notiser flerspråkiga.

## Testning

```powershell
node scripts/check-portal-languages.mjs
npm run build
```

Testskriptet säkerställer att svenska/engelska nycklar matchar
och att komponenternas statiska `t('key')` finns. Prova också
att byta språk, uppdatera sidan och testa med en mobil bredd;
välj och spara samma konto-, rapport- eller centralvärden i båda språk.

Inga förändringar i databas eller Docker krävs för denna språkmeny.
