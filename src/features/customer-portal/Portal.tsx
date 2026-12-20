import {AccountRuleConsent} from './AccountRuleConsent';
import { VehicleRegister } from '@/features/loans-vehicles/VehicleRegister';
import { LoanRegister } from '@/features/loans-vehicles/LoanRegister';
import { PushSettings, usePushSettings } from '@/features/push/PushSettings';
import { disconnectPush } from '@/features/push/pushApi';
import { InstallAppButton } from '@/features/push/InstallAppButton';
import { useEffect, useRef, useState } from 'react';
import type { ReactNode } from 'react';
import { CustomerAgencyManager } from '@/features/customer-portal/CustomerAgencyManager';
import { agencyApi } from '@/features/agency-portal/agencyApi';
import type { AgencySelection } from '@/features/agency-portal/agencyApi';
import { logout } from '@/features/auth/authApi';
import { ProfileForm, useProfileLanguage } from '@/features/onboarding/AccountProfileCard';
import type { AccountProfile } from '@/features/onboarding/accountHubApi';
import '@/shared/ui/portal-menu.css';
import { ReportingCenterCard } from '@/features/customer-portal/ReportingCenterCard';
import type { AuthUser } from '@/features/auth/authApi';
import { getReports, getNotices, markNoticesRead } from '@/features/connections/connectionApi';
import type { Report, Notice } from '@/features/connections/connectionApi';
import { MonthlyReports } from '@/features/customer-portal/MonthlyReports';
import { portalRequest } from '@/features/customer-portal/portalRequest';
import '@/shared/ui/dashboard.css';
import { CustomerNavigation } from './CustomerNavigation';
import type { CustomerPage } from './CustomerNavigation';
import { AccountingJournal } from '@/features/accounting-journal/AccountingJournal';

function StatusPill({ tone, children }: { tone: string; children: ReactNode }) {
  return <span className={`taxora-chip taxora-chip-${tone}`}>
    <span aria-hidden="true">{tone === 'success' ? '✓' : tone === 'warning' ? '◷' : '•'}</span>
    {children}
  </span>;
}

export function Portal({ brand, user, onLogout, initialProfile }: { brand: ReactNode; user: AuthUser; onLogout: () => void; initialProfile: AccountProfile }) {
  const [page, setPage] = useState<CustomerPage>('home');
  const [uploadRequest, setUploadRequest] = useState(0);
  const navigatePage = (next: CustomerPage) => { setPage(next); window.scrollTo({top:0}); };
  const [pending, setPending] = useState(false);
  const [message, setMessage] = useState('');
  const [error, setError] = useState('');
  const [reports, setReports] = useState<Report[]>([]);
  const [notices, setNotices] = useState<Notice[]>([]);
  const [agency, setAgency] = useState<AgencySelection | null>(null);
  const [loading, setLoading] = useState(true);
  const [reportError, setReportError] = useState(false);
  const [reportAttempt, setReportAttempt] = useState(0);
  const reportGeneration = useRef(0);
  const [agencyUnavailable, setAgencyUnavailable] = useState(false);
  const [noticesUnavailable, setNoticesUnavailable] = useState(false);
  const [profile, setProfile] = useState(initialProfile);
  const { language, toggle: toggleLanguage } = useProfileLanguage();
  const sv = language === 'sv';
  const push = usePushSettings(user.id);
  const [hideNudge, setHideNudge] = useState(false);
  type Panel = 'menu' | 'account' | 'center' | 'agency' | 'push' | 'language' | 'support' | 'notices' | 'loans' | 'vehicles';
  const [panel, setPanel] = useState<Panel>('menu');
  const dialog = useRef<HTMLDialogElement>(null);
  const openPanel = (next: Panel) => {
    setPanel(next);
    if (!dialog.current?.open) dialog.current?.showModal();
  };
  const closePanel = () => dialog.current?.close();
  const unread = notices.filter(notice => !notice.readAt).length;
  const [reading, setReading] = useState(false);
  const [readError, setReadError] = useState(false);
  const readNotices = async () => {
    const ids = notices.filter(notice => !notice.readAt).map(notice => notice.id);
    if (!ids.length || reading) return;
    setReading(true); setReadError(false);
    try {
      const { readAt } = await markNoticesRead(ids);
      setNotices(previous => previous.map(notice => ids.includes(notice.id) ? { ...notice, readAt: notice.readAt ?? readAt } : notice));
    } catch { setReadError(true); }
    finally { setReading(false); }
  };
  const entries: { panel: Panel; icon: string; title: string; detail?: string }[] = [
    { panel: 'account', icon: 'account', title: sv ? 'Kontouppgifter' : 'Account details' },
    { panel: 'center', icon: 'center', title: sv ? 'Redovisningscentral' : 'Reporting centre' },
    { panel: 'vehicles', icon: 'vehicles', title: sv ? 'Fordon' : 'Vehicles' },
    { panel: 'loans', icon: 'loans', title: sv ? 'Lån och finansiering' : 'Loans and financing' },
    { panel: 'agency', icon: 'agency', title: sv ? 'Redovisningsbyrå' : 'Accounting firm' },
    { panel: 'push', icon: 'bell', title: sv ? 'Notiser' : 'Notifications', detail: push.busy ? undefined : push.active ? (sv ? 'Aktiverade' : 'Enabled') : (sv ? 'Ej aktiverade' : 'Not enabled') },
    { panel: 'language', icon: 'language', title: sv ? 'Språk' : 'Language', detail: sv ? 'Svenska' : 'English' },
    { panel: 'support', icon: 'support', title: sv ? 'Hjälp och support' : 'Help and support' },
  ];
  const heading = panel === 'menu' ? (sv ? 'Mitt konto' : 'My account') : panel === 'notices' ? (sv ? 'Meddelanden' : 'Messages') : entries.find(item => item.panel === panel)?.title;
  useEffect(() => {
    let alive = true;
    const controller = new AbortController();
    const refresh = () => { if (document.visibilityState === 'visible') void portalRequest(getNotices, controller.signal).then(value => { if (alive) {setNotices(value);setNoticesUnavailable(false);} }).catch(() => {if(alive)setNoticesUnavailable(true);}); };
    refresh();
    document.addEventListener('visibilitychange', refresh);
    const timer = window.setInterval(refresh, 60000);
    return () => { alive = false; controller.abort(); document.removeEventListener('visibilitychange', refresh); window.clearInterval(timer); };
  }, []);

  useEffect(() => {
    const params = new URLSearchParams(location.search);
    const link = params.get('link');
    if (link === 'success') setMessage('Google-kontot har kopplats till Taxora.');
    else if (link) setError('Google-kontot kunde inte kopplas. Kontrollera din verifierade e-postadress.');
    if (link) history.replaceState({}, '', '/app/foretag');

    const controller = new AbortController();
    portalRequest(agencyApi.selection, controller.signal)
      .then(value => {if (!controller.signal.aborted) {setAgency(value);setAgencyUnavailable(false);}})
      .catch(() => {if (!controller.signal.aborted) setAgencyUnavailable(true);});
    return () => controller.abort();
  }, []);

  useEffect(() => {
    const controller = new AbortController();
    const generation = ++reportGeneration.current;
    const current = () => !controller.signal.aborted && generation === reportGeneration.current;
    setLoading(true);setReportError(false);
    portalRequest(getReports, controller.signal)
      .then(value => {if (current()) setReports(value);})
      .catch(() => {if (current()) setReportError(true);})
      .finally(() => {if (current()) setLoading(false);});
    return () => controller.abort();
  }, [reportAttempt]);

  const signOut = async () => {
    if (push.busy) return;
    setPending(true); setError('');
    try { await disconnectPush(); await logout(); onLogout(); }
    catch { setError('Kunde inte logga ut. Försök igen.'); }
    finally { setPending(false); }
  };

  const agencyConnected = agency?.status === 'active';
  const agencyPending = agency?.status === 'pending_agency' || agency?.status === 'pending_email';
  const agencyName = agency?.agencyName || agency?.invitedEmail;

  return <div className="portal-shell taxora-customer-shell">
    <header className="portal-header"><div className="portal-header-inner">
      {brand}<span className="portal-header-label">Kundportal</span>
      <div className="portal-header-actions taxora-header-tools">
        <button type="button" className="taxora-header-icon" aria-label={(sv ? 'Meddelanden' : 'Messages') + (unread ? ' (' + unread + ')' : '')} aria-haspopup="dialog" onClick={() => { openPanel('notices'); void portalRequest(getNotices).then(value=>{setNotices(value);setNoticesUnavailable(false);}).catch(()=>setNoticesUnavailable(true)); }}>
          <MenuIcon name="bell"/>{unread > 0 && <span className="taxora-unread" aria-hidden="true">{unread > 99 ? '99+' : unread}</span>}
        </button>
        <button type="button" className="taxora-header-icon" aria-label={sv ? 'Öppna kontomeny' : 'Open account menu'} aria-haspopup="dialog" onClick={() => openPanel('menu')}><MenuIcon name="menu"/></button>
      </div>
    </div></header>
    <div className="taxora-customer-layout">
    <main className="portal-main taxora-dashboard">
      <div className="taxora-customer-home" hidden={page!=='home'}>
      <span className="eyebrow">MIN ÖVERSIKT</span>
      <h1>Översikt</h1>
      <p className="portal-intro">Ditt Taxora-konto och bokföringsunderlag samlat på ett ställe.<br/>
        <span className="taxora-signed-in">Inloggad som <strong>{user.email}</strong></span>
      </p>
      {message && <p className="portal-feedback" role="status">{message}</p>}
      {error && <p className="portal-feedback portal-feedback-error" role="alert">{error}</p>}
      {!push.busy && !push.active && !hideNudge && (push.config?.enabled || !push.supported) && <section className="taxora-push-nudge" aria-label={sv ? 'Aktivera notiser' : 'Enable notifications'}>
        <MenuIcon name="bell"/><div><strong>{sv ? 'Missa inga viktiga påminnelser' : 'Never miss an important reminder'}</strong><p>{sv ? 'Få en notis när din redovisningsbyrå efterfrågar en månadsrapport.' : 'Get notified when your accounting firm requests a monthly report.'}</p></div>
        <button className="portal-minor-action" type="button" onClick={() => openPanel('push')}>{sv ? 'Hantera notiser' : 'Manage notifications'}</button>
        <button className="taxora-header-icon" type="button" onClick={() => setHideNudge(true)} aria-label={sv ? 'Dölj påminnelsen' : 'Dismiss reminder'}><MenuIcon name="close"/></button>
      </section>}
      <div className="taxora-dashboard-grid">
        <MonthlyReports uploadRequest={uploadRequest} reports={reports} reportsLoading={loading} reportsFailed={reportError}
          onRetryReports={()=>{setLoading(true);setReportError(false);setReportAttempt(n=>n+1);}}
          onReportsChanged={async () => {
            const generation=++reportGeneration.current;
            setLoading(true);setReportError(false);
            try {
              const value=await portalRequest(getReports);
              if(generation===reportGeneration.current)setReports(value);
            } catch(e) {
              if(generation===reportGeneration.current)setReportError(true);
              throw e;
            } finally {if(generation===reportGeneration.current)setLoading(false);}
          }}/>
      </div>
      </div>
      <div className="taxora-customer-accounting" hidden={page!=='accounting'}>{page==='accounting' && <AccountingJournal sv={sv}/>}</div>
    </main>
    <CustomerNavigation page={page} sv={sv} onHome={()=>navigatePage('home')}
      onAttach={()=>{navigatePage('home');setUploadRequest(n=>n+1);}}
      onAccounting={()=>navigatePage('accounting')} onSettings={()=>openPanel('menu')}/>
    </div>
    <dialog ref={dialog} className="taxora-account-dialog" aria-labelledby="taxora-account-dialog-title" onClick={event => { if (event.target === event.currentTarget) closePanel(); }}>
      <div className="taxora-account-dialog-inner">
        <div className="taxora-account-dialog-head">
          {panel !== 'menu' && panel !== 'notices' && <button className="taxora-header-icon" type="button" onClick={() => setPanel('menu')} aria-label={sv ? 'Tillbaka' : 'Back'}><MenuIcon name="back"/></button>}
          <h2 id="taxora-account-dialog-title">{heading}</h2>
          <button type="button" className="taxora-header-icon" aria-label={sv ? 'Stäng' : 'Close'} onClick={closePanel}><MenuIcon name="close"/></button>
        </div>
        {panel === 'menu' && <>
          <div className="taxora-menu-identity"><span className="taxora-menu-avatar"><MenuIcon name="account"/></span><div><strong>{profile.companyName}</strong><p>{profile.firstName} {profile.lastName}</p><small>{user.email}</small></div></div>
          <nav aria-label={sv ? 'Kontoinställningar' : 'Account settings'} className="taxora-menu-list">
            {entries.map(item => <button key={item.panel} type="button" onClick={() => setPanel(item.panel)}><MenuIcon name={item.icon}/><span>{item.title}</span>{item.detail && <small>{item.detail}</small>}<MenuIcon name="chevron"/></button>)}
          </nav>
          <div className="taxora-menu-footer"><InstallAppButton/><button type="button" className="taxora-menu-logout" disabled={pending || push.busy} onClick={() => void signOut()}><MenuIcon name="logout"/>{pending ? (sv ? 'Loggar ut …' : 'Signing out …') : (sv ? 'Logga ut' : 'Sign out')}</button>{error && <p role="alert">{error}</p>}</div>
        </>}
        {panel === 'account' && <AccountRuleConsent/>}
        {panel === 'account' && <ProfileForm profile={profile} portal="taxi" language={language} onSaved={setProfile}/>}
        {panel === 'vehicles' && <VehicleRegister/>}
        {panel === 'loans' && <LoanRegister/>}
        {panel === 'center' && <ReportingCenterCard busy={pending}/>}
        {panel === 'agency' && <section className="taxora-accounting-card" aria-labelledby="taxora-accounting-title">
          <div className="taxora-accounting-top">
            <h2 id="taxora-accounting-title">Redovisningsbyrå</h2>
            <div className="taxora-accounting-summary">
              <strong>{agencyUnavailable ? (sv?'Byråstatus kunde inte hämtas':'Could not load accounting firm status') : agencyConnected ? agencyName || 'Ansluten redovisningsbyrå' : agencyPending ? agencyName || 'Förfrågan skickad' : 'Ingen redovisningsbyrå ansluten'}</strong>
              <StatusPill tone={agencyConnected ? 'success' : agencyPending ? 'warning' : 'neutral'}>
                {agencyUnavailable ? 'Status okänd' : agencyConnected ? 'Ansluten' : agencyPending ? 'Inväntar svar' : 'Inte ansluten'}
              </StatusPill>
              <p>{agencyUnavailable ? 'Försök igen genom att uppdatera sidan.' : agencyConnected ? 'Din byrå kan läsa dina rapportuppgifter via Taxora.' : agencyPending ? 'Underlagen delas först när förfrågan har godkänts.' : 'Välj eller bjud in din redovisningsbyrå för att dela underlag.'}</p>
            </div>
          </div>
          <div id="taxora-accounting-manage" className="taxora-accounting-manage"><CustomerAgencyManager onChange={async () => {setAgency(await portalRequest(agencyApi.selection));setAgencyUnavailable(false);}} /></div>
        </section>}
        {panel === 'push' && <PushSettings state={push} language={language}/>}
        {panel === 'language' && <div className="taxora-language-options"><button type="button" aria-pressed={sv} onClick={() => { if (!sv) toggleLanguage(); }}>Svenska {sv && '✓'}</button><button type="button" aria-pressed={!sv} onClick={() => { if (sv) toggleLanguage(); }}>English {!sv && '✓'}</button></div>}
        {panel === 'support' && <div className="taxora-support-content"><p>{sv ? 'Hitta svar på vanliga frågor om Taxora.' : 'Find answers to common questions about Taxora.'}</p><a href="/#support" target="_blank" rel="noopener noreferrer" className="portal-minor-action">{sv ? 'Vanliga frågor och support' : 'FAQ and support'}</a></div>}
        {panel === 'notices' && <div className="taxora-notice-list">{unread > 0 && <button type="button" className="portal-minor-action" onClick={() => void readNotices()} disabled={reading}>{sv ? 'Markera alla som lästa' : 'Mark all as read'}</button>}{readError && <p role="alert">{sv ? 'Kunde inte uppdatera lässtatus. Försök igen.' : 'Could not update read status. Try again.'}</p>}{noticesUnavailable && <p role="alert">{sv?'Meddelanden kunde inte hämtas. Öppna meddelanden igen för att försöka på nytt.':'Could not load messages. Reopen messages to retry.'}</p>}{notices.length === 0 ? (noticesUnavailable ? null : <p>{sv ? 'Du har inga meddelanden just nu.' : 'You have no messages right now.'}</p>) : notices.map(notice => <article key={notice.id} className={notice.readAt ? '' : 'taxora-notice-unread'}><p>{notice.message}</p><time dateTime={notice.createdAt}>{new Date(notice.createdAt).toLocaleString(sv ? 'sv-SE' : 'en-GB')}</time></article>)}</div>}
      </div>
    </dialog>
  </div>;
}

function MenuIcon({ name }: { name: string }) {
  const paths: Record<string, ReactNode> = {
    menu: <path d="M4 6h16M4 12h16M4 18h16"/>,
    bell: <><path d="M18 8a6 6 0 0 0-12 0c0 7-3 7-3 9h18c0-2-3-2-3-9"/><path d="M10 21h4"/></>,
    account: <><circle cx="12" cy="8" r="3"/><path d="M5 21v-2a7 7 0 0 1 14 0v2"/></>,
    center: <><rect x="3" y="4" width="18" height="16" rx="2"/><path d="M7 8h10M7 12h10M7 16h5"/></>,
    agency: <><path d="M4 21V5l8-2 8 2v16M2 21h20M8 8h1m6 0h1M8 12h1m6 0h1M10 21v-5h4v5"/></>,
    vehicles: <><path d="M5 17v3m14-3v3M3 13l3-7h12l3 7v4H3v-4h18M7 15h1m8 0h1"/></>,
    loans: <><path d="M3 9h18L12 3 3 9ZM5 10v8m5-8v8m4-8v8m5-8v8M3 21h18"/></>,
    language: <><circle cx="12" cy="12" r="9"/><path d="M3 12h18M12 3c4 4 4 14 0 18-4-4-4-14 0-18Z"/></>,
    support: <><circle cx="12" cy="12" r="9"/><path d="M9 9a3 3 0 1 1 4 3c-1 .5-1 1-1 2m0 3h.01"/></>,
    logout: <path d="M10 4H4v16h6m-1-8h12m-4-4 4 4-4 4"/>,
    close: <path d="m6 6 12 12M18 6 6 18"/>,
    back: <path d="m14 6-6 6 6 6"/>,
    chevron: <path d="m9 6 6 6-6 6"/>
  };
  return <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">{paths[name]}</svg>;
}
