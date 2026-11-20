import { createContext, useContext, useEffect, useMemo, useState } from 'react';
import type { ReactNode } from 'react';

export type PortalLanguage = 'sv' | 'en';
type Dictionary = Record<string, string>;
const STORAGE_KEY = 'taxora.portal.language';

const sv: Dictionary = {
  'portal.title':'Kundportal', 'portal.logout':'Logga ut',
  'portal.eyebrow':'MIN ÖVERSIKT', 'portal.overview':'Översikt',
  'portal.intro':'Ditt Taxora-konto, anslutningar och bokföringsunderlag samlat på ett ställe.',
  'portal.signedIn':'Inloggad som', 'portal.loading':'Hämtar kontouppgifter …',
  'portal.loadError':'Vissa uppgifter kunde inte hämtas. Uppdatera sidan för att försöka igen.',
  'portal.logoutError':'Kunde inte logga ut. Försök igen.',
  'portal.connectError':'Kunde inte starta anslutningen.',
  'portal.googleLinked':'Google-kontot har kopplats till Taxora.',
  'portal.googleFailed':'Google-kontot kunde inte kopplas. Kontrollera din verifierade e-postadress.',
  'portal.reportsStep':'03 · RAPPORTER', 'portal.reportsTitle':'Dina bokföringsunderlag',
  'portal.latestPeriod':'Senast avslutade månad:', 'portal.otherSources':'Andra datakällor',
  'portal.planned':'Planerad integration', 'portal.coming':'Kommer senare',
  'portal.sourcesNote':'Uber och Bolt är andra typer av datakällor än redovisningscentraler. Integrationerna är planerade och inte anslutna.',
  'portal.agency':'Redovisningsbyrå', 'portal.agencyConnectedName':'Ansluten redovisningsbyrå',
  'portal.agencyRequestSent':'Förfrågan skickad', 'portal.agencyNone':'Ingen redovisningsbyrå ansluten',
  'portal.connected':'Ansluten', 'portal.awaiting':'Inväntar svar',
  'portal.notConnected':'Inte ansluten',
  'portal.agencyConnectedDesc':'Din byrå kan läsa dina rapportuppgifter via Taxora.',
  'portal.agencyPendingDesc':'Underlagen delas först när förfrågan har godkänts.',
  'portal.agencyNoneDesc':'Välj eller bjud in din redovisningsbyrå för att dela underlag.',
  'portal.close':'Stäng', 'portal.manageAgency':'Hantera byrå', 'portal.messages':'Meddelanden',
  'profile.step':'01 · KONTO','profile.title':'Ditt Taxora-konto',
  'profile.loading':'Hämtar din profil …','profile.first':'Förnamn','profile.last':'Efternamn',
  'profile.email':'E-post:', 'profile.saving':'Sparar …', 'profile.save':'Spara uppgifter',
  'profile.saved':'Dina uppgifter har sparats.','profile.loadError':'Kunde inte hämta kontouppgifter.',
  'profile.saveError':'Kunde inte spara uppgifterna.',
  'center.step':'02 · REDOVISNINGSCENTRAL','center.title':'Anslut din redovisningscentral',
  'center.loading':'Hämtar valbara centraler …','center.legend':'Vilken central hanterar dina taxameteruppgifter?',
  'center.connected':'Ansluten','center.pending':'Inloggning ej slutförd',
  'center.reauth':'Kräver inloggning','center.disconnected':'Inte ansluten',
  'center.coming':'Kommer senare','center.unknown':'Planerad integration',
  'center.akarnetDescription':'Åkarnet-rapporter',
  'center.loadingError':'Kunde inte hämta redovisningscentraler.',
  'center.selectError':'Valet kunde inte sparas.',
  'center.selectedAkarnet':'Åkarnet är valt. Anslutningen hanteras separat.',
  'center.selectedNovacab':'Novacab är valt. Integrationen är ännu inte tillgänglig.',
  'center.pendingHelp':'Åkarnets inloggningsflöde återstår att integrera. Ingen rapport hämtas ännu.',
  'center.prepare':'Förbered Åkarnet-anslutning','center.lastExport':'Senaste registrerade hämtning:',
  'center.plannedHelp':'Koppling och automatisk hämtning för denna källa är ännu inte tillgängliga.',
  'center.chosen':'Du har valt','center.choose':'Välj en central för att komma igång.',
  'center.footnote':'Du kan ändra ditt val senare. En central räknas som ansluten först när inloggningen är verifierad.',

  'center.signInRequired':'För att hämta rapporter behöver du först logga in på ditt Åkarnet-konto via Taxora.',
  'center.connect':'Anslut till Åkarnet',
  'center.reconnect':'Återanslut till Åkarnet',
  'center.authUnavailable':'Inloggningen via Taxora är ännu inte färdigbyggd. Knappen aktiveras först när en säker, verifierad anslutning finns.',
  'center.authenticated':'Åkarnet-kontot har verifierats av Taxora. En ansluten rapportmotor krävs fortfarande för automatiska hämtningar.',
  'center.pendingLegacy':'En tidigare anslutningsbegäran sparades, men ingen färdig Åkarnet-inloggning är verifierad.',
  'history.connectFirst':'Anslut och verifiera ditt Åkarnet-konto innan du begär en ny månadsrapport. Tidigare sparade väntande perioder ligger kvar.',

  'report.title':'Månadsrapporter','report.yearLabel':'Rapportår',
  'report.previousYear':'Föregående år','report.nextYear':'Nästa år',
  'report.month':'Månad','report.shifts':'Körpass','report.revenue':'Totalt inkört',
  'report.vat':'Moms (6 %)','report.status':'Status','report.documents':'Underlag',
  'report.noMonths':'Inga avslutade månader för det valda året ännu.',
  'report.noActivity':'Hämtad – ingen aktivitet','report.fetched':'Hämtad',
  'report.connect':'Anslut Åkarnet','report.queued':'Väntar på hämtning',
  'report.running':'Hämtas','report.reauth':'Kräver inloggning',
  'report.failed':'Misslyckad','report.review':'Under kontroll',
  'report.unknown':'Status okänd','report.notFetched':'Inte hämtad',
  'report.refreshPending':'Ny hämtning väntar','report.shiftsNone':'0 körpass · Ingen aktivitet',
  'report.readyNoDocument':'Rapport klar. Öppna underlag aktiveras när dokumentlagret finns.',
  'report.notVerified':'Rapporten har ännu inte verifierats.',
  'report.oldPreserved':'Ny hämtning väntar. Det tidigare underlaget finns kvar.',
  'report.moreMonths':'Visa alla månader','report.fewerMonths':'Visa färre månader',
  'report.hint':'Belopp och körpass visas när dessa uppgifter finns i Taxora. En tom månad räknas som hämtad först när den har verifierats.',
  'report.downloadUnavailable':'Nedladdning aktiveras när dokumentlagret är anslutet',
  'report.previewUnavailable':'Förhandsgranskning är inte tillgänglig ännu',
  'report.download':'Ladda ned underlag för','report.preview':'Visa underlag för',
  'report.mobileAria':'Månadsrapporter i mobilvy',
  'report.jobsError':'Kunde inte hämta status för beställningar.',
  'history.title':'Hämta Åkarnet-underlag',
  'history.description':'Välj bland de senaste 12 avslutade månaderna. En misslyckad begäran ligger kvar tills den kan hanteras.',
  'history.month':'Månad','history.saving':'Sparar …','history.request':'Begär Åkarnet-underlag',
  'history.queued':'Rapportbegäran sparad. Statusen visas i tabellen när den har uppdaterats.',
  'history.waiting':'Rapportbegäran sparad. Anslut Åkarnet för att kunna hämta perioden.',
  'history.reauth':'Rapportbegäran sparad. Återanslut Åkarnet för att fortsätta.',
  'history.running':'Hämtning pågår.',
  'history.error':'Begäran misslyckades.',
  'history.note':'Begäran sparas i Taxora. Åkarnet-hämtningen kräver en ansluten serverconnector; ingen export påbörjas enbart av knappen i prototypen.',
  'agency.step':'04 · REDOVISNING','agency.title':'Redovisningsbyrå',
  'agency.intro':'Få underlagen till rätt redovisningsekonom – utan mejl fram och tillbaka.',
  'agency.view':'Välj portalvy','agency.driver':'För taxiföretagare',
  'agency.accountant':'För redovisningsbyråer','agency.loading':'Hämtar redovisningsuppgifter …',
  'agency.choose':'Välj din redovisningsbyrå',
  'agency.chooseDesc':'Välj en ansluten byrå. Byrån får en förfrågan och behöver godkänna den innan något bokföringsunderlag kan delas.',
  'agency.selectPlaceholder':'Välj redovisningsbyrå …',
  'agency.noneInDirectory':'Inga verifierade redovisningsbyråer finns i katalogen ännu. Bjud in din ekonom nedan.',
  'agency.sendRequest':'Skicka förfrågan','agency.missing':'Hittar du inte din redovisningsbyrå?',
  'agency.hideInvite':'Dölj inbjudan','agency.inviteByEmail':'Bjud in med e-postadress',
  'agency.accountantEmail':'Din redovisningsekonoms e-postadress',
  'agency.sendInvite':'Skicka inbjudan','agency.current':'NUVARANDE KOPPLING',
  'agency.connectedStatus':'Ansluten – byrån har åtkomst',
  'agency.awaitingApproval':'Inväntar godkännande',
  'agency.currentActiveDesc':'Din redovisningsbyrå kan se dina bokföringsrapporter i sin Taxora-portal.',
  'agency.currentPendingDesc':'Inga rapporter delas innan mottagaren accepterat förfrågan.',
  'agency.confirmRevoke':'Vill du ta bort redovisningsbyråns åtkomst eller avbryta förfrågan?',
  'agency.revoke':'Återkalla åtkomst','agency.cancelRequest':'Avbryt förfrågan',
  'agency.portal':'Redovisningsportal',
  'agency.portalIntro':'Ett Taxora-konto räcker. Här ser du de kunder som valt din byrå och vilka förfrågningar som väntar.',
  'agency.register':'Registrera din redovisningsbyrå','agency.firmName':'Byråns namn',
  'agency.organizationNumber':'Organisationsnummer','agency.create':'Skapa byråprofil',
  'agency.registrationNote':'Profilen kan ta emot inbjudningar direkt. Katalogvisning kräver separat granskning.',
  'agency.listed':'Listad byrå','agency.review':'Väntar på kataloggranskning',
  'agency.requests':'Förfrågningar','agency.noRequests':'Inga nya förfrågningar.',
  'agency.customer':'Kund','agency.type':'Typ','agency.action':'Åtgärd',
  'agency.emailInvite':'E-postinbjudan','agency.directoryChoice':'Vald via katalog',
  'agency.accept':'Acceptera','agency.decline':'Avböj',
  'agency.createFirst':'Skapa först en byråprofil för att kunna acceptera inbjudningar.',
  'agency.customers':'Mina taxikunder','agency.noCustomers':'Inga anslutna kunder ännu. När en förfrågan accepteras visas kunden här.',
  'agency.viewReports':'Visa underlag','agency.reportsFor':'Rapporter för',
  'agency.noReports':'Inga bokföringsunderlag har skapats ännu. Åkarnet-exporten är fortfarande under utveckling.',
  'agency.period':'Period','agency.source':'Källa','agency.status':'Status',
  'agency.unknownError':'Ett okänt fel uppstod.',
  'agency.actionDone':'Begäran har behandlats.',
  'server.genericError':'Ett fel inträffade. Försök igen.',
};
const en: Dictionary = {
  'portal.title':'Customer portal','portal.logout':'Log out',
  'portal.eyebrow':'MY OVERVIEW','portal.overview':'Overview',
  'portal.intro':'Your Taxora account, connections and accounting records in one place.',
  'portal.signedIn':'Signed in as','portal.loading':'Loading account details…',
  'portal.loadError':'Some information could not be loaded. Refresh the page and try again.',
  'portal.logoutError':'Could not log out. Please try again.',
  'portal.connectError':'Could not start the connection.',
  'portal.googleLinked':'Your Google account was linked to Taxora.',
  'portal.googleFailed':'Your Google account could not be linked. Check your verified email address.',
  'portal.reportsStep':'03 · REPORTS','portal.reportsTitle':'Your accounting records',
  'portal.latestPeriod':'Most recent completed month:','portal.otherSources':'Other data sources',
  'portal.planned':'Integration planned','portal.coming':'Coming later',
  'portal.sourcesNote':'Uber and Bolt are different data sources from reporting centers. These integrations are planned but not connected.',
  'portal.agency':'Accounting firm','portal.agencyConnectedName':'Connected accounting firm',
  'portal.agencyRequestSent':'Request sent','portal.agencyNone':'No accounting firm connected',
  'portal.connected':'Connected','portal.awaiting':'Awaiting response',
  'portal.notConnected':'Not connected',
  'portal.agencyConnectedDesc':'Your firm can view your report details through Taxora.',
  'portal.agencyPendingDesc':'Reports are shared only after the request is approved.',
  'portal.agencyNoneDesc':'Choose or invite your accounting firm to share reports.',
  'portal.close':'Close','portal.manageAgency':'Manage firm','portal.messages':'Messages',
  'profile.step':'01 · ACCOUNT','profile.title':'Your Taxora account',
  'profile.loading':'Loading your profile…','profile.first':'First name','profile.last':'Last name',
  'profile.email':'Email:','profile.saving':'Saving…','profile.save':'Save details',
  'profile.saved':'Your details have been saved.','profile.loadError':'Could not load your account details.',
  'profile.saveError':'Could not save your details.',
  'center.step':'02 · REPORTING CENTER','center.title':'Connect your reporting center',
  'center.loading':'Loading reporting centers…','center.legend':'Which center handles your taxi meter records?',
  'center.connected':'Connected','center.pending':'Sign-in not completed',
  'center.reauth':'Sign-in required','center.disconnected':'Not connected',
  'center.coming':'Coming later','center.unknown':'Integration planned',
  'center.akarnetDescription':'Åkarnet reports',
  'center.loadingError':'Could not load reporting centers.',
  'center.selectError':'Could not save the selection.',
  'center.selectedAkarnet':'Åkarnet selected. Account connection is managed separately.',
  'center.selectedNovacab':'Novacab selected. This integration is not yet available.',
  'center.pendingHelp':'The Åkarnet sign-in flow is not yet integrated. No reports have been fetched.',
  'center.prepare':'Prepare Åkarnet connection','center.lastExport':'Last recorded export:',
  'center.plannedHelp':'Connecting and automatically fetching data from this source is not available yet.',
  'center.chosen':'You selected','center.choose':'Select a center to get started.',
  'center.footnote':'You can change your selection later. A center is connected only after sign-in has been verified.',

  'center.signInRequired':'To fetch reports, you first need to sign in to your Åkarnet account through Taxora.',
  'center.connect':'Connect to Åkarnet',
  'center.reconnect':'Reconnect to Åkarnet',
  'center.authUnavailable':'Taxora sign-in for Åkarnet is not implemented yet. This button will become available when a secure, verified connection exists.',
  'center.authenticated':'Your Åkarnet account has been verified by Taxora. Automatic downloads still require a connected report worker.',
  'center.pendingLegacy':'An earlier connection request was saved, but no completed Åkarnet sign-in has been verified.',
  'history.connectFirst':'Connect and verify your Åkarnet account before requesting a new monthly report. Previously queued periods remain saved.',

  'report.title':'Monthly reports','report.yearLabel':'Report year',
  'report.previousYear':'Previous year','report.nextYear':'Next year',
  'report.month':'Month','report.shifts':'Shifts','report.revenue':'Total earnings',
  'report.vat':'VAT (6%)','report.status':'Status','report.documents':'Documents',
  'report.noMonths':'No completed months for the selected year yet.',
  'report.noActivity':'Fetched – no activity','report.fetched':'Fetched',
  'report.connect':'Connect Åkarnet','report.queued':'Awaiting fetch',
  'report.running':'Fetching','report.reauth':'Sign-in required',
  'report.failed':'Failed','report.review':'Under review',
  'report.unknown':'Unknown status','report.notFetched':'Not fetched',
  'report.refreshPending':'Another fetch is pending','report.shiftsNone':'0 shifts · No activity',
  'report.readyNoDocument':'Report ready. Document viewing will be enabled when storage is connected.',
  'report.notVerified':'This report has not yet been verified.',
  'report.oldPreserved':'A new fetch is pending. The previous report is still available.',
  'report.moreMonths':'Show all months','report.fewerMonths':'Show fewer months',
  'report.hint':'Amounts and shifts are shown when Taxora has the relevant data. An empty month is marked as fetched only after verification.',
  'report.downloadUnavailable':'Downloads will be available when document storage is connected',
  'report.previewUnavailable':'Preview is not available yet',
  'report.download':'Download records for','report.preview':'View records for',
  'report.mobileAria':'Monthly reports on mobile',
  'report.jobsError':'Could not load request statuses.',
  'history.title':'Fetch Åkarnet records',
  'history.description':'Choose from the last 12 completed months. A failed request remains saved until it can be handled.',
  'history.month':'Month','history.saving':'Saving…','history.request':'Request Åkarnet records',
  'history.queued':'Report request saved. Its status will appear when the table refreshes.',
  'history.waiting':'Request saved. Connect Åkarnet to fetch this month.',
  'history.reauth':'Request saved. Reconnect Åkarnet to continue.',
  'history.running':'The report is being fetched.',
  'history.error':'Request failed.',
  'history.note':'Your request is saved in Taxora. Fetching from Åkarnet requires a connected server-side integration; this prototype button does not export any data on its own.',
  'agency.step':'04 · ACCOUNTING','agency.title':'Accounting firm',
  'agency.intro':'Get your records to the right accountant – without back-and-forth emails.',
  'agency.view':'Choose portal view','agency.driver':'For taxi operators',
  'agency.accountant':'For accounting firms','agency.loading':'Loading accounting details…',
  'agency.choose':'Choose your accounting firm',
  'agency.chooseDesc':'Select a connected firm. The firm must approve your request before any accounting records can be shared.',
  'agency.selectPlaceholder':'Select an accounting firm…',
  'agency.noneInDirectory':'No verified accounting firms are listed yet. Invite your accountant below.',
  'agency.sendRequest':'Send request','agency.missing':"Can't find your accounting firm?",
  'agency.hideInvite':'Hide invitation','agency.inviteByEmail':'Invite by email',
  'agency.accountantEmail':"Your accountant's email address",
  'agency.sendInvite':'Send invitation','agency.current':'CURRENT CONNECTION',
  'agency.connectedStatus':'Connected – the firm has access',
  'agency.awaitingApproval':'Awaiting approval',
  'agency.currentActiveDesc':'Your accounting firm can view your accounting reports in its Taxora portal.',
  'agency.currentPendingDesc':'No reports are shared until the recipient accepts the request.',
  'agency.confirmRevoke':"Remove your accounting firm's access or cancel the request?",
  'agency.revoke':'Revoke access','agency.cancelRequest':'Cancel request',
  'agency.portal':'Accounting portal',
  'agency.portalIntro':'One Taxora account is enough. View customers who selected your firm and requests awaiting action.',
  'agency.register':'Register your accounting firm','agency.firmName':'Firm name',
  'agency.organizationNumber':'Registration number','agency.create':'Create firm profile',
  'agency.registrationNote':'The profile can receive invitations immediately. Directory listing requires a separate review.',
  'agency.listed':'Listed firm','agency.review':'Awaiting directory review',
  'agency.requests':'Requests','agency.noRequests':'No new requests.',
  'agency.customer':'Customer','agency.type':'Type','agency.action':'Action',
  'agency.emailInvite':'Email invitation','agency.directoryChoice':'Selected from directory',
  'agency.accept':'Accept','agency.decline':'Decline',
  'agency.createFirst':'Create a firm profile before accepting invitations.',
  'agency.customers':'My taxi customers','agency.noCustomers':'No connected customers yet. Accepted requests will appear here.',
  'agency.viewReports':'View records','agency.reportsFor':'Reports for',
  'agency.noReports':'No accounting records have been created yet. Åkarnet export is still under development.',
  'agency.period':'Period','agency.source':'Source','agency.status':'Status',
  'agency.unknownError':'An unknown error occurred.',
  'agency.actionDone':'Your request has been processed.',
  'server.genericError':'Something went wrong. Please try again.',
};

const languages: Record<PortalLanguage, Dictionary> = { sv, en };
export function translatePortal(language: PortalLanguage, key: string): string {
  return languages[language][key] ?? sv[key] ?? key;
}

function initialLanguage(): PortalLanguage {
  try { return window.localStorage.getItem(STORAGE_KEY) === 'en' ? 'en' : 'sv'; }
  catch { return 'sv'; }
}
type ContextValue = {
  language: PortalLanguage;
  setLanguage: (language: PortalLanguage) => void;
  t: (key: string) => string;
  locale: string;
};
const PortalLanguageContext = createContext<ContextValue | null>(null);

export function PortalLanguageProvider({ children }: { children: ReactNode }) {
  const [language, setLanguage] = useState<PortalLanguage>(initialLanguage);
  useEffect(() => {
    try { window.localStorage.setItem(STORAGE_KEY, language); } catch { /* browser may block storage */ }
    document.documentElement.lang = language;
    return () => { document.documentElement.lang = 'sv'; };
  }, [language]);
  const value = useMemo<ContextValue>(() => ({
    language, setLanguage,
    t: (key: string) => translatePortal(language, key),
    locale: language === 'sv' ? 'sv-SE' : 'en-GB'
  }), [language]);
  return <PortalLanguageContext.Provider value={value}>{children}</PortalLanguageContext.Provider>;
}

export function usePortalLanguage(): ContextValue {
  const value = useContext(PortalLanguageContext);
  if (!value) throw new Error('PortalLanguageProvider is missing');
  return value;
}

// Only available in the authenticated portal; the public landing page is untouched.
export function PortalLanguageSwitcher() {
  const { language, setLanguage } = usePortalLanguage();
  return <div className="taxora-language-switcher" role="group" aria-label="Language / Språk">
    {([['sv','🇸🇪','Svenska'], ['en','🇬🇧','English']] as const).map(([code, flag, label]) =>
      <button key={code} type="button" className={`taxora-language-flag${language === code ? ' is-active' : ''}`}
        lang={code} title={label} aria-label={label} aria-pressed={language === code}
        onClick={() => setLanguage(code)}>
        <span aria-hidden="true">{flag}</span>
      </button>)}
  </div>;
}
