import { useEffect, useState } from 'react';
import type { ReactNode } from 'react';
import { AgencyHub } from './AgencyHub';
import { agencyApi } from './agencyApi';
import type { AgencySelection } from './agencyApi';
import { logout } from './authApi';
import { AccountProfileCard } from './AccountProfileCard';
import { ReportingCenterCard } from './ReportingCenterCard';
import type { AuthUser } from './authApi';
import { getConnection, getReports, getNotices, requestAkarnet } from './connectionApi';
import type { AkarnetState, Report, Notice } from './connectionApi';
import { MonthlyReports, StatusChip, reportStatus } from './MonthlyReports';
import { PortalLanguageProvider, PortalLanguageSwitcher, usePortalLanguage } from './portalI18n';
import './dashboard.css';

function StatusPill({ tone, children }: { tone: string; children: ReactNode }) {
  return <span className={`taxora-chip taxora-chip-${tone}`}>
    <span aria-hidden="true">{tone === 'success' ? '✓' : tone === 'warning' ? '◷' : '•'}</span>
    {children}
  </span>;
}

function PortalContent({ brand, user, onLogout }: { brand: ReactNode; user: AuthUser; onLogout: () => void }) {
  const { language, locale, t } = usePortalLanguage();
  const [pending, setPending] = useState(false);
  const [message, setMessage] = useState('');
  const [error, setError] = useState('');
  const [connection, setConnection] = useState<AkarnetState | null>(null);
  const [reports, setReports] = useState<Report[]>([]);
  const [notices, setNotices] = useState<Notice[]>([]);
  const [agency, setAgency] = useState<AgencySelection | null>(null);
  const [agencyOpen, setAgencyOpen] = useState(false);
  const [loading, setLoading] = useState(true);

  useEffect(() => {
    const params = new URLSearchParams(location.search);
    const link = params.get('link');
    if (link === 'success') setMessage(t('portal.googleLinked'));
    else if (link) setError(t('portal.googleFailed'));
    if (link) history.replaceState({}, '', '/portal');

    let alive = true;
    Promise.allSettled([getConnection(), getReports(), getNotices(), agencyApi.selection()])
      .then(results => {
        if (!alive) return;
        if (results[0].status === 'fulfilled') setConnection(results[0].value);
        if (results[1].status === 'fulfilled') setReports(results[1].value);
        if (results[2].status === 'fulfilled') setNotices(results[2].value);
        if (results[3].status === 'fulfilled') setAgency(results[3].value);
        if (results.some(result => result.status === 'rejected')) {
          setError(t('portal.loadError'));
        }
      })
      .finally(() => { if (alive) setLoading(false); });
    return () => { alive = false; };
  }, []);

  const connect = async () => {
    setPending(true); setMessage(''); setError('');
    try {
      const response = await requestAkarnet();
      setMessage(language === 'en' ? (response.status === 'pending_auth' ? t('center.pendingHelp') : t('portal.connectError')) : response.message);
      setConnection(await getConnection());
    } catch (e: unknown) {
      setError(language === 'en' ? t('portal.connectError') : e instanceof Error ? e.message : t('portal.connectError'));
    } finally { setPending(false); }
  };

  const signOut = async () => {
    setPending(true); setError('');
    try { await logout(); onLogout(); }
    catch { setError(t('portal.logoutError')); }
    finally { setPending(false); }
  };

  const latestClosed = new Date();
  latestClosed.setDate(1);
  latestClosed.setMonth(latestClosed.getMonth() - 1);
  const lastMonthKey = `${latestClosed.getFullYear()}-${String(latestClosed.getMonth() + 1).padStart(2, '0')}`;
  const lastReport = reports.find(report => report.source.toLowerCase() === 'akarnet' && report.period.startsWith(lastMonthKey));
  const latestReportStatus = reportStatus(lastReport?.status, language);

  const agencyConnected = agency?.status === 'active';
  const agencyPending = agency?.status === 'pending_agency' || agency?.status === 'pending_email';
  const agencyName = agency?.agencyName || agency?.invitedEmail;

  return <div className="portal-shell">
    <header className="portal-header"><div className="portal-header-inner">
      {brand}<span className="portal-header-label">{t('portal.title')}</span>
      <div className="taxora-header-actions"><PortalLanguageSwitcher/>
      <button type="button" className="portal-signout" onClick={signOut} disabled={pending}>{t('portal.logout')}</button></div>
    </div></header>
    <main className="portal-main taxora-dashboard">
      <span className="eyebrow">{t('portal.eyebrow')}</span>
      <h1>{t('portal.overview')}</h1>
      <p className="portal-intro">{t('portal.intro')}<br/>
        <span className="taxora-signed-in">{t('portal.signedIn')} <strong>{user.email}</strong></span>
      </p>
      {message && <p className="portal-feedback" role="status">{message}</p>}
      {error && <p className="portal-feedback portal-feedback-error" role="alert">{error}</p>}
      {loading ? <p className="taxora-loading">{t('portal.loading')}</p> : <>
        <div className="portal-panels taxora-summary-cards">
          <AccountProfileCard email={user.email}/>
          <ReportingCenterCard connection={connection} pending={pending} onPrepareAkarnet={connect}/>
          <section className="portal-panel">
            <span className="portal-step">{t('portal.reportsStep')}</span>
            <h2>{t('portal.reportsTitle')}</h2>
            <StatusChip status={latestReportStatus}/>
            <p className="portal-muted">{t('portal.latestPeriod')} {latestClosed.toLocaleDateString(locale, { month: 'long', year: 'numeric' })}</p>
          </section>
        </div>

        <div className="taxora-dashboard-grid">
          <MonthlyReports reports={reports}/>
          <section className="taxora-connections-card" aria-labelledby="taxora-connections-title">
            <h2 id="taxora-connections-title">{t('portal.otherSources')}</h2>
            <div className="taxora-provider-row">
              <strong className="taxora-provider-logo taxora-provider-uber">Uber</strong>
              <div className="taxora-provider-details"><strong>Uber</strong><span>{t('portal.planned')}</span></div>
              <StatusPill tone="neutral">{t('portal.coming')}</StatusPill>
            </div>
            <div className="taxora-provider-row">
              <strong className="taxora-provider-logo taxora-provider-bolt">Bolt</strong>
              <div className="taxora-provider-details"><strong>Bolt</strong><span>{t('portal.planned')}</span></div>
              <StatusPill tone="neutral">{t('portal.coming')}</StatusPill>
            </div>
            <p className="taxora-connections-note">{t('portal.sourcesNote')}</p>
          </section>
        </div>

        <section className="taxora-accounting-card" aria-labelledby="taxora-accounting-title">
          <div className="taxora-accounting-top">
            <h2 id="taxora-accounting-title">{t('portal.agency')}</h2>
            <div className="taxora-accounting-summary">
              <strong>{agencyConnected ? agencyName || t('portal.agencyConnectedName') : agencyPending ? agencyName || t('portal.agencyRequestSent') : t('portal.agencyNone')}</strong>
              <StatusPill tone={agencyConnected ? 'success' : agencyPending ? 'warning' : 'neutral'}>
                {agencyConnected ? t('portal.connected') : agencyPending ? t('portal.awaiting') : t('portal.notConnected')}
              </StatusPill>
              <p>{agencyConnected ? t('portal.agencyConnectedDesc') : agencyPending ? t('portal.agencyPendingDesc') : t('portal.agencyNoneDesc')}</p>
            </div>
            <button type="button" className="portal-minor-action" onClick={() => setAgencyOpen(v => !v)} aria-expanded={agencyOpen} aria-controls="taxora-accounting-manage">
              {agencyOpen ? t('portal.close') : t('portal.manageAgency')}
            </button>
          </div>
          {agencyOpen && <div id="taxora-accounting-manage" className="taxora-accounting-manage"><AgencyHub /></div>}
        </section>
        {notices.length > 0 && <section className="taxora-notices" aria-label="Meddelanden">
          <h2>{t('portal.messages')}</h2>
          {notices.slice(0, 5).map(notice => <p key={notice.id}>{notice.message}</p>)}
        </section>}
      </>}
    </main>
  </div>;
}

// Keep the approved public landing page untouched; the language menu belongs to the signed-in portal.
export function Portal(props: { brand: ReactNode; user: AuthUser; onLogout: () => void }) {
  return <PortalLanguageProvider><PortalContent {...props}/></PortalLanguageProvider>;
}
