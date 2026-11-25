import { useEffect, useState } from 'react';
import type { ReactNode } from 'react';
import { CustomerAgencyManager } from './CustomerAgencyManager';
import { agencyApi } from './agencyApi';
import type { AgencySelection } from './agencyApi';
import { logout } from './authApi';
import { AccountProfileCard } from './AccountProfileCard';
import { ReportingCenterCard } from './ReportingCenterCard';
import type { AkarnetFeedback } from './ReportingCenterCard';
import { AkarnetCloudLogin } from './AkarnetCloudLogin';
import type { AuthUser } from './authApi';
import { getConnection, getReports, getNotices, getSyncActivity, startAkarnetLogin, collectAkarnetMonth, cloudLoginConfig, cloudLoginStart, collectAkarnetCloudMonth } from './connectionApi';
import type { AkarnetState, Report, Notice, SyncRun } from './connectionApi';
import { MonthlyReports, StatusChip, reportStatus } from './MonthlyReports';
import { SyncProgress, isSyncActive } from './SyncProgress';
import './dashboard.css';

function formattedDate(value: string | null | undefined): string | null {
  if (!value) return null;
  const parsed = new Date(value);
  return Number.isNaN(parsed.getTime()) ? null : parsed.toLocaleDateString('sv-SE');
}

function connectionLabel(connection: AkarnetState | null): string {
  if (connection?.connected) return 'Konto verifierat';
  if (connection?.status === 'pending_auth') return 'Väntar på inloggning';
  if (connection?.status === 'reauth_required') return 'Kräver inloggning';
  return 'Inte ansluten';
}

function connectionTone(connection: AkarnetState | null): string {
  return connection?.connected ? 'success' : connection?.status === 'pending_auth' || connection?.status === 'reauth_required' ? 'warning' : 'neutral';
}

function StatusPill({ tone, children }: { tone: string; children: ReactNode }) {
  return <span className={`taxora-chip taxora-chip-${tone}`}>
    <span aria-hidden="true">{tone === 'success' ? '✓' : tone === 'warning' ? '◷' : '•'}</span>
    {children}
  </span>;
}

export function Portal({ brand, user, onLogout }: { brand: ReactNode; user: AuthUser; onLogout: () => void }) {
  const [pending, setPending] = useState(false);
  const [connecting, setConnecting] = useState(false);
  const [akarnetFeedback, setAkarnetFeedback] = useState<AkarnetFeedback | null>(null);
  const [cloudSessionId, setCloudSessionId] = useState<string | null>(null);
  const [cloudDevice, setCloudDevice] = useState<'desktop' | 'mobile'>('desktop');
  const [cloudViewport, setCloudViewport] = useState({ width: 1280, height: 720 });
  const [pendingPeriod, setPendingPeriod] = useState<string | null>(null);
  const [message, setMessage] = useState('');
  const [error, setError] = useState('');
  const [connection, setConnection] = useState<AkarnetState | null>(null);
  const [reports, setReports] = useState<Report[]>([]);
  const [notices, setNotices] = useState<Notice[]>([]);
  const [agency, setAgency] = useState<AgencySelection | null>(null);
  const [agencyOpen, setAgencyOpen] = useState(false);
  const [syncRun, setSyncRun] = useState<SyncRun | null>(null);
  const [loading, setLoading] = useState(true);

  useEffect(() => {
    const params = new URLSearchParams(location.search);
    const link = params.get('link');
    if (link === 'success') setMessage('Google-kontot har kopplats till Taxora.');
    else if (link) setError('Google-kontot kunde inte kopplas. Kontrollera din verifierade e-postadress.');
    if (link) history.replaceState({}, '', '/app/foretag');

    let alive = true;
    Promise.allSettled([getConnection(), getReports(), getNotices(), agencyApi.selection(), getSyncActivity()])
      .then(results => {
        if (!alive) return;
        if (results[0].status === 'fulfilled') setConnection(results[0].value);
        if (results[1].status === 'fulfilled') setReports(results[1].value);
        if (results[2].status === 'fulfilled') setNotices(results[2].value);
        if (results[3].status === 'fulfilled') setAgency(results[3].value);
        if (results[4].status === 'fulfilled') setSyncRun(results[4].value.run);
        if (results.some(result => result.status === 'rejected')) {
          setError('Vissa uppgifter kunde inte hämtas. Uppdatera sidan för att försöka igen.');
        }
      })
      .finally(() => { if (alive) setLoading(false); });
    return () => { alive = false; };
  }, []);

  useEffect(() => {
    // Playwright opens its own Chrome window in this local demo.
    // Refresh immediately when the user returns to the Taxora tab.
    let alive = true;
    const refresh = () => {
      if (!alive || document.visibilityState !== 'visible') return;
      Promise.all([getConnection(), getReports(), getNotices(), getSyncActivity()])
        .then(([conn, reportList, noticeList, activity]) => {
          if (!alive) return;
          setConnection(conn); setReports(reportList); setNotices(noticeList); setSyncRun(activity.run);
        })
        .catch(() => { /* Keep last known verified state; never invent success. */ });
    };
    const timer = window.setInterval(refresh,
      connection?.status === 'pending_auth' || isSyncActive(syncRun) ||
      syncRun?.state === 'awaiting_login' ? 4000 : 30000);
    document.addEventListener('visibilitychange', refresh);
    window.addEventListener('focus', refresh);
    return () => {
      alive = false;
      window.clearInterval(timer);
      document.removeEventListener('visibilitychange', refresh);
      window.removeEventListener('focus', refresh);
    };
  }, [connection?.status, syncRun?.state, syncRun?.id]);
  const connect = async () => {
    setPending(true); setConnecting(true); setAkarnetFeedback(null); setMessage(''); setError('');
    try {
      const cloud = await cloudLoginConfig().catch(() => ({ enabled: false }));
      if (cloud.enabled) {
        const device = window.matchMedia('(max-width: 700px) and (pointer: coarse)').matches ? 'mobile' : 'desktop';
        const viewport = {
          width: Math.max(320, Math.min(1280, device === 'mobile' ? window.innerWidth : window.innerWidth - 64)),
          height: Math.max(320, Math.min(844, window.innerHeight - (device === 'mobile' ? 120 : 160)))
        };
        const response = await cloudLoginStart(device, viewport);
        setCloudViewport(viewport);
        setCloudDevice(device);
        setCloudSessionId(response.sessionId);

      } else if (location.hostname === 'localhost' || location.hostname === '127.0.0.1') {
        const response = await startAkarnetLogin();
        setAkarnetFeedback({ tone: 'info', message: response.message });
        const [conn, activity] = await Promise.all([getConnection(), getSyncActivity()]);
        setConnection(conn);
        setSyncRun(activity.run);
      } else {
        throw new Error('Åkarnets molninloggning är ännu inte aktiverad i denna miljö.');
      }
    } catch (e: unknown) {
      setAkarnetFeedback({ tone: 'error', message: e instanceof Error ? e.message : 'Kunde inte starta anslutningen.' });
      try { setSyncRun((await getSyncActivity()).run); }
      catch { /* Preserve the actual connection error. */ }
    } finally { setPending(false); setConnecting(false); }
  };

  const collectMonth = async (period: string) => {
    setPendingPeriod(period); setMessage(''); setError('');
    try {
      const hosted = location.hostname !== 'localhost' && location.hostname !== '127.0.0.1';
      const result = hosted ? await collectAkarnetCloudMonth(period)
        : await collectAkarnetMonth(period);
      setMessage(result.message);
      const [conn, activity] = await Promise.all([getConnection(), getSyncActivity()]);
      setConnection(conn);
      setSyncRun(activity.run);
    } catch (e: unknown) {
      setError(e instanceof Error ? e.message : 'Kunde inte starta månadshämtningen.');
      // Even if the API rejects a duplicate launch, refresh the real run:
      // the older active job should be shown and its buttons disabled.
      try {
        const activity = await getSyncActivity();
        setSyncRun(activity.run);
      } catch { /* Keep last verified state; don't hide the original error. */ }
    } finally { setPendingPeriod(null); }
  };

  const signOut = async () => {
    setPending(true); setError('');
    try { await logout(); onLogout(); }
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
    {cloudSessionId && <AkarnetCloudLogin sessionId={cloudSessionId} device={cloudDevice} viewport={cloudViewport}
      onClose={() => setCloudSessionId(null)}
      onFailed={message => {
        setAkarnetFeedback({ tone: 'error', message });
      }}
      onConnected={async () => {
        try {
          const conn = await getConnection();
          setConnection(conn);
          setAkarnetFeedback(conn.connected && conn.sessionSaved && conn.status !== 'reauth_required'
            ? { tone: 'success', message: 'Åkarnet-kontot är verifierat och anslutet.' }
            : { tone: 'info', message: 'Verifieringen är klar. Uppdatera sidan för aktuell anslutningsstatus.' });
        } catch {
          setAkarnetFeedback({ tone: 'info', message: 'Verifieringen är klar. Uppdatera sidan för aktuell anslutningsstatus.' });
        }
      }}/>}
    <header className="portal-header"><div className="portal-header-inner">
      {brand}<span className="portal-header-label">Kundportal</span>
      <button type="button" className="portal-signout" onClick={signOut} disabled={pending}>Logga ut</button>
    </div></header>
    <main className="portal-main taxora-dashboard">
      <span className="eyebrow">MIN ÖVERSIKT</span>
      <h1>Översikt</h1>
      <p className="portal-intro">Ditt Taxora-konto, anslutningar och bokföringsunderlag samlat på ett ställe.<br/>
        <span className="taxora-signed-in">Inloggad som <strong>{user.email}</strong></span>
      </p>
      {message && <p className="portal-feedback" role="status">{message}</p>}
      {error && <p className="portal-feedback portal-feedback-error" role="alert">{error}</p>}
      {loading ? <p className="taxora-loading">Hämtar kontouppgifter …</p> : <>
        <div className="portal-panels taxora-summary-cards">
          <AccountProfileCard email={user.email}/>
          <ReportingCenterCard connection={connection}
            busy={pending || pendingPeriod !== null || (!!syncRun && ['queued','awaiting_login','fetching','validating'].includes(syncRun.state))}
            connecting={connecting} awaitingLogin={syncRun?.state === 'awaiting_login'}
            feedback={akarnetFeedback} onConnectAkarnet={connect}/>
          <section className="portal-panel">
            <span className="portal-step">03 · RAPPORTER</span>
            <h2>Dina bokföringsunderlag</h2>
            <StatusChip status={latestReportStatus}/>
            <p className="portal-muted">Senast avslutade månad: {latestClosed.toLocaleDateString('sv-SE', { month: 'long', year: 'numeric' })}</p>
          </section>
        </div>

        {syncRun && <SyncProgress run={syncRun} />}

        <div className="taxora-dashboard-grid">
          <MonthlyReports reports={reports} activeRun={syncRun} pendingPeriod={pendingPeriod} onCollectMonth={collectMonth} onReportsChanged={async () => setReports(await getReports())}/>
          <section className="taxora-connections-card" aria-labelledby="taxora-connections-title">
            <h2 id="taxora-connections-title">Anslutningar</h2>
            <div className="taxora-provider-row">
              <strong className="taxora-provider-logo taxora-provider-akarnet">åkarnet</strong>
              <div className="taxora-provider-details"><strong>Åkarnet</strong>
                <span>{formattedDate(connection?.lastExportedAt) ? `Senast hämtad: ${formattedDate(connection?.lastExportedAt)}` : connection?.connected ? (reports.some(r => r.source === 'akarnet' && ['completed_empty', 'pending_review', 'completed'].includes(r.status)) ? 'Rapportperioder kontrollerade – se månadsöversikten' : 'Ingen rapportperiod kontrollerad ännu') : 'Inte kopplad till Taxora ännu'}</span>
              </div>
              <StatusPill tone={connectionTone(connection)}>{connectionLabel(connection)}</StatusPill>
            </div>
            <div className="taxora-provider-row">
              <strong className="taxora-provider-logo taxora-provider-uber">Uber</strong>
              <div className="taxora-provider-details"><strong>Uber</strong><span>Planerad integration</span></div>
              <StatusPill tone="neutral">Kommer senare</StatusPill>
            </div>
            <div className="taxora-provider-row">
              <strong className="taxora-provider-logo taxora-provider-bolt">Bolt</strong>
              <div className="taxora-provider-details"><strong>Bolt</strong><span>Planerad integration</span></div>
              <StatusPill tone="neutral">Kommer senare</StatusPill>
            </div>
            <p className="taxora-connections-note">Välj Hämta vid valfri avslutad månad. Taxora försöker först återanvända en krypterat sparad session. Om den har gått ut måste du logga in igen. Historiska datumfält behöver verifieras mot Åkarnets faktiska formulär.</p>
          </section>
        </div>

        <section className="taxora-accounting-card" aria-labelledby="taxora-accounting-title">
          <div className="taxora-accounting-top">
            <h2 id="taxora-accounting-title">Redovisningsbyrå</h2>
            <div className="taxora-accounting-summary">
              <strong>{agencyConnected ? agencyName || 'Ansluten redovisningsbyrå' : agencyPending ? agencyName || 'Förfrågan skickad' : 'Ingen redovisningsbyrå ansluten'}</strong>
              <StatusPill tone={agencyConnected ? 'success' : agencyPending ? 'warning' : 'neutral'}>
                {agencyConnected ? 'Ansluten' : agencyPending ? 'Inväntar svar' : 'Inte ansluten'}
              </StatusPill>
              <p>{agencyConnected ? 'Din byrå kan läsa dina rapportuppgifter via Taxora.' : agencyPending ? 'Underlagen delas först när förfrågan har godkänts.' : 'Välj eller bjud in din redovisningsbyrå för att dela underlag.'}</p>
            </div>
            <button type="button" className="portal-minor-action" onClick={() => setAgencyOpen(v => !v)} aria-expanded={agencyOpen} aria-controls="taxora-accounting-manage">
              {agencyOpen ? 'Stäng' : 'Hantera byrå'}
            </button>
          </div>
          {agencyOpen && <div id="taxora-accounting-manage" className="taxora-accounting-manage"><CustomerAgencyManager onChange={async () => setAgency(await agencyApi.selection())} /></div>}
        </section>
        {notices.length > 0 && <section className="taxora-notices" aria-label="Meddelanden">
          <h2>Meddelanden</h2>
          {notices.slice(0, 5).map(notice => <p key={notice.id}>{notice.message}</p>)}
        </section>}
      </>}
    </main>
  </div>;
}
