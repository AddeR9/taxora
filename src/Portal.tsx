import { PushSettings, usePushSettings } from './PushSettings';
import { disconnectPush } from './pushApi';
import { InstallAppButton } from './InstallAppButton';
import { useEffect, useRef, useState } from 'react';
import type { ReactNode } from 'react';
import { CustomerAgencyManager } from './CustomerAgencyManager';
import { agencyApi } from './agencyApi';
import type { AgencySelection } from './agencyApi';
import { logout } from './authApi';
import { ProfileForm, useProfileLanguage } from './AccountProfileCard';
import type { AccountProfile } from './accountHubApi';
import './portal-menu.css';
import { ReportingCenterCard } from './ReportingCenterCard';
import type { AuthUser } from './authApi';
import { getReports, getNotices, markNoticesRead } from './connectionApi';
import type { Report, Notice } from './connectionApi';
import { MonthlyReports, StatusChip, reportStatus } from './MonthlyReports';
import './dashboard.css';
import { LedgerPreview } from './LedgerPreview';

function StatusPill({ tone, children }: { tone: string; children: ReactNode }) {
  return <span className={`taxora-chip taxora-chip-${tone}`}>
    <span aria-hidden="true">{tone === 'success' ? '✓' : tone === 'warning' ? '◷' : '•'}</span>
    {children}
  </span>;
}

export function Portal({ brand, user, onLogout, initialProfile }: { brand: ReactNode; user: AuthUser; onLogout: () => void; initialProfile: AccountProfile }) {
  const [pending, setPending] = useState(false);
  const [showLedgerDemo, setShowLedgerDemo] = useState(false);
  const ledgerDemoEnabled = import.meta.env.DEV && import.meta.env.VITE_TAXORA_LEDGER_DEMO === 'true';
  const [message, setMessage] = useState('');
  const [error, setError] = useState('');
  const [reports, setReports] = useState<Report[]>([]);
  const [notices, setNotices] = useState<Notice[]>([]);
  const [agency, setAgency] = useState<AgencySelection | null>(null);
  const [loading, setLoading] = useState(true);
  const [profile, setProfile] = useState(initialProfile);
  const { language, toggle: toggleLanguage } = useProfileLanguage();
  const sv = language === 'sv';
  const push = usePushSettings(user.id);
  const [hideNudge, setHideNudge] = useState(false);
  type Panel = 'menu' | 'account' | 'center' | 'agency' | 'push' | 'language' | 'support' | 'notices';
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
    { panel: 'agency', icon: 'agency', title: sv ? 'Redovisningsbyrå' : 'Accounting firm' },
    { panel: 'push', icon: 'bell', title: sv ? 'Notiser' : 'Notifications', detail: push.busy ? undefined : push.active ? (sv ? 'Aktiverade' : 'Enabled') : (sv ? 'Ej aktiverade' : 'Not enabled') },
    { panel: 'language', icon: 'language', title: sv ? 'Språk' : 'Language', detail: sv ? 'Svenska' : 'English' },
    { panel: 'support', icon: 'support', title: sv ? 'Hjälp och support' : 'Help and support' },
  ];
  const heading = panel === 'menu' ? (sv ? 'Mitt konto' : 'My account') : panel === 'notices' ? (sv ? 'Meddelanden' : 'Messages') : entries.find(item => item.panel === panel)?.title;
  useEffect(() => {
    let alive = true;
    const refresh = () => { if (document.visibilityState === 'visible') void getNotices().then(value => { if (alive) setNotices(value); }).catch(() => {}); };
    document.addEventListener('visibilitychange', refresh);
    const timer = window.setInterval(refresh, 60000);
    return () => { alive = false; document.removeEventListener('visibilitychange', refresh); window.clearInterval(timer); };
  }, []);

  useEffect(() => {
    const params = new URLSearchParams(location.search);
    const link = params.get('link');
    if (link === 'success') setMessage('Google-kontot har kopplats till Taxora.');
    else if (link) setError('Google-kontot kunde inte kopplas. Kontrollera din verifierade e-postadress.');
    if (link) history.replaceState({}, '', '/app/foretag');

    let alive = true;
    Promise.allSettled([getReports(), getNotices(), agencyApi.selection()])
      .then(results => {
        if (!alive) return;
        if (results[0].status === 'fulfilled') setReports(results[0].value);
        if (results[1].status === 'fulfilled') setNotices(results[1].value);
        if (results[2].status === 'fulfilled') setAgency(results[2].value);
        if (results.some(result => result.status === 'rejected')) {
          setError('Vissa uppgifter kunde inte hämtas. Uppdatera sidan för att försöka igen.');
        }
      })
      .finally(() => { if (alive) setLoading(false); });
    return () => { alive = false; };
  }, []);

  const signOut = async () => {
    if (push.busy) return;
    setPending(true); setError('');
    try { await disconnectPush(); await logout(); onLogout(); }
    catch { setError('Kunde inte logga ut. Försök igen.'); }
    finally { setPending(false); }
  };

  const latestClosed = new Date();
  latestClosed.setDate(1);
  latestClosed.setMonth(latestClosed.getMonth() - 1);
  const lastMonthKey = `${latestClosed.getFullYear()}-${String(latestClosed.getMonth() + 1).padStart(2, '0')}`;
  const lastReport = reports.find(report => report.source.toLowerCase() === 'akarnet' && report.period.startsWith(lastMonthKey));
  const latestReportStatus = reportStatus(lastReport?.status);

  const agencyConnected = agency?.status === 'active';
  const agencyPending = agency?.status === 'pending_agency' || agency?.status === 'pending_email';
  const agencyName = agency?.agencyName || agency?.invitedEmail;

  return <div className="portal-shell">
    <header className="portal-header"><div className="portal-header-inner">
      {brand}<span className="portal-header-label">Kundportal</span>
      <div className="portal-header-actions taxora-header-tools">
        <button type="button" className="taxora-header-icon" aria-label={(sv ? 'Meddelanden' : 'Messages') + (unread ? ' (' + unread + ')' : '')} aria-haspopup="dialog" onClick={() => { openPanel('notices'); void getNotices().then(setNotices).catch(() => {}); }}>
          <MenuIcon name="bell"/>{unread > 0 && <span className="taxora-unread" aria-hidden="true">{unread > 99 ? '99+' : unread}</span>}
        </button>
        <button type="button" className="taxora-header-icon" aria-label={sv ? 'Öppna kontomeny' : 'Open account menu'} aria-haspopup="dialog" onClick={() => openPanel('menu')}><MenuIcon name="menu"/></button>
      </div>
    </div></header>
    <main className="portal-main taxora-dashboard">
      {ledgerDemoEnabled && <button type="button" className="ledger-secondary ledger-demo-switch" onClick={() => setShowLedgerDemo(v => !v)}>{showLedgerDemo ? (sv ? 'Tillbaka till underlag' : 'Back to documents') : (sv ? 'Bokföring · Demo' : 'Bookkeeping · Demo')}</button>}
      {ledgerDemoEnabled && showLedgerDemo ? <LedgerPreview sv={sv}/> : <>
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
      {loading ? <p className="taxora-loading">Hämtar kontouppgifter …</p> : <>
        <div className="portal-panels taxora-summary-cards taxora-single-summary">
          <section className="portal-panel">
            <span className="portal-step">RAPPORTER</span>
            <h2>Dina bokföringsunderlag</h2>
            <StatusChip status={latestReportStatus}/>
            <p className="portal-muted">Senast avslutade månad: {latestClosed.toLocaleDateString('sv-SE', { month: 'long', year: 'numeric' })}</p>
          </section>
        </div>


        <div className="taxora-dashboard-grid">
          <MonthlyReports reports={reports} onReportsChanged={async () => setReports(await getReports())}/>

        </div>

      </>}
      </>}
    </main>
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
        {panel === 'account' && <ProfileForm profile={profile} portal="taxi" language={language} onSaved={setProfile}/>}
        {panel === 'center' && <ReportingCenterCard busy={pending}/>}
        {panel === 'agency' && <section className="taxora-accounting-card" aria-labelledby="taxora-accounting-title">
          <div className="taxora-accounting-top">
            <h2 id="taxora-accounting-title">Redovisningsbyrå</h2>
            <div className="taxora-accounting-summary">
              <strong>{agencyConnected ? agencyName || 'Ansluten redovisningsbyrå' : agencyPending ? agencyName || 'Förfrågan skickad' : 'Ingen redovisningsbyrå ansluten'}</strong>
              <StatusPill tone={agencyConnected ? 'success' : agencyPending ? 'warning' : 'neutral'}>
                {agencyConnected ? 'Ansluten' : agencyPending ? 'Inväntar svar' : 'Inte ansluten'}
              </StatusPill>
              <p>{agencyConnected ? 'Din byrå kan läsa dina rapportuppgifter via Taxora.' : agencyPending ? 'Underlagen delas först när förfrågan har godkänts.' : 'Välj eller bjud in din redovisningsbyrå för att dela underlag.'}</p>
            </div>
          </div>
          <div id="taxora-accounting-manage" className="taxora-accounting-manage"><CustomerAgencyManager onChange={async () => setAgency(await agencyApi.selection())} /></div>
        </section>}
        {panel === 'push' && <PushSettings state={push} language={language}/>}
        {panel === 'language' && <div className="taxora-language-options"><button type="button" aria-pressed={sv} onClick={() => { if (!sv) toggleLanguage(); }}>Svenska {sv && '✓'}</button><button type="button" aria-pressed={!sv} onClick={() => { if (sv) toggleLanguage(); }}>English {!sv && '✓'}</button></div>}
        {panel === 'support' && <div className="taxora-support-content"><p>{sv ? 'Hitta svar på vanliga frågor om Taxora.' : 'Find answers to common questions about Taxora.'}</p><a href="/#support" target="_blank" rel="noopener noreferrer" className="portal-minor-action">{sv ? 'Vanliga frågor och support' : 'FAQ and support'}</a></div>}
        {panel === 'notices' && <div className="taxora-notice-list">{unread > 0 && <button type="button" className="portal-minor-action" onClick={() => void readNotices()} disabled={reading}>{sv ? 'Markera alla som lästa' : 'Mark all as read'}</button>}{readError && <p role="alert">{sv ? 'Kunde inte uppdatera lässtatus. Försök igen.' : 'Could not update read status. Try again.'}</p>}{notices.length === 0 ? <p>{sv ? 'Du har inga meddelanden just nu.' : 'You have no messages right now.'}</p> : notices.map(notice => <article key={notice.id} className={notice.readAt ? '' : 'taxora-notice-unread'}><p>{notice.message}</p><time dateTime={notice.createdAt}>{new Date(notice.createdAt).toLocaleString(sv ? 'sv-SE' : 'en-GB')}</time></article>)}</div>}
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
    language: <><circle cx="12" cy="12" r="9"/><path d="M3 12h18M12 3c4 4 4 14 0 18-4-4-4-14 0-18Z"/></>,
    support: <><circle cx="12" cy="12" r="9"/><path d="M9 9a3 3 0 1 1 4 3c-1 .5-1 1-1 2m0 3h.01"/></>,
    logout: <path d="M10 4H4v16h6m-1-8h12m-4-4 4 4-4 4"/>,
    close: <path d="m6 6 12 12M18 6 6 18"/>,
    back: <path d="m14 6-6 6 6 6"/>,
    chevron: <path d="m9 6 6 6-6 6"/>
  };
  return <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">{paths[name]}</svg>;
}
