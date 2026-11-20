import { useEffect, useState } from 'react';
import type { ReactNode } from 'react';
import { AgencyHub } from './AgencyHub';
import { agencyApi } from './agencyApi';
import type { AgencySelection } from './agencyApi';
import { logout, startGoogleLink } from './authApi';
import type { AuthUser } from './authApi';
import { getConnection, getReports, getNotices, requestAkarnet } from './connectionApi';
import type { AkarnetState, Report, Notice } from './connectionApi';
import { MonthlyReports, StatusChip, reportStatus } from './MonthlyReports';
import './dashboard.css';

function formattedDate(value: string | null | undefined): string | null {
  if (!value) return null;
  const parsed = new Date(value);
  return Number.isNaN(parsed.getTime()) ? null : parsed.toLocaleDateString('sv-SE');
}

function connectionLabel(connection: AkarnetState | null): string {
  if (connection?.connected) return 'Ansluten';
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
    if (link === 'success') setMessage('Google-kontot har kopplats till Taxora.');
    else if (link) setError('Google-kontot kunde inte kopplas. Kontrollera din verifierade e-postadress.');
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
          setError('Vissa uppgifter kunde inte hämtas. Uppdatera sidan för att försöka igen.');
        }
      })
      .finally(() => { if (alive) setLoading(false); });
    return () => { alive = false; };
  }, []);

  const connect = async () => {
    setPending(true); setMessage(''); setError('');
    try {
      const response = await requestAkarnet();
      setMessage(response.message);
      setConnection(await getConnection());
    } catch (e: unknown) {
      setError(e instanceof Error ? e.message : 'Kunde inte starta anslutningen.');
    } finally { setPending(false); }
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
          <section className="portal-panel">
            <span className="portal-step">01 · KONTO</span>
            <h2>Ditt Taxora-konto</h2>
            <StatusPill tone="success">Verifierat</StatusPill>
            <p className="portal-muted">Google: {user.googleLinked ? 'Kopplat' : 'Inte kopplat'}</p>
            {!user.googleLinked && <button className="portal-minor-action" type="button" onClick={startGoogleLink}>Koppla Google</button>}
          </section>
          <section className="portal-panel">
            <span className="portal-step">02 · ÅKARNET</span>
            <h2>Din Åkarnet-koppling</h2>
            <StatusPill tone={connectionTone(connection)}>{connectionLabel(connection)}</StatusPill>
            {formattedDate(connection?.lastExportedAt) && <p className="portal-muted">Senast hämtad: {formattedDate(connection?.lastExportedAt)}</p>}
            {!connection?.connected && connection?.status !== 'pending_auth' && <button type="button" className="portal-minor-action taxora-connection-action" onClick={connect} disabled={pending}>Förbered Åkarnet-anslutning</button>}
            {connection?.status === 'pending_auth' && <p className="portal-muted">Anslutningen väntar på autentisering. Ingen rapport hämtas ännu.</p>}
          </section>
          <section className="portal-panel">
            <span className="portal-step">03 · RAPPORTER</span>
            <h2>Dina bokföringsunderlag</h2>
            <StatusChip status={latestReportStatus}/>
            <p className="portal-muted">Senast avslutade månad: {latestClosed.toLocaleDateString('sv-SE', { month: 'long', year: 'numeric' })}</p>
          </section>
        </div>

        <div className="taxora-dashboard-grid">
          <MonthlyReports reports={reports}/>
          <section className="taxora-connections-card" aria-labelledby="taxora-connections-title">
            <h2 id="taxora-connections-title">Anslutningar</h2>
            <div className="taxora-provider-row">
              <strong className="taxora-provider-logo taxora-provider-akarnet">åkarnet</strong>
              <div className="taxora-provider-details"><strong>Åkarnet</strong>
                <span>{formattedDate(connection?.lastExportedAt) ? `Senast hämtad: ${formattedDate(connection?.lastExportedAt)}` : connection?.connected ? 'Ingen hämtning registrerad ännu' : 'Inte aktiv i Taxora ännu'}</span>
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
            <p className="taxora-connections-note">En lokal Playwright-hämtning kopplas inte automatiskt till Taxora-portalen. Den här vyn visar endast API:ts status.</p>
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
          {agencyOpen && <div id="taxora-accounting-manage" className="taxora-accounting-manage"><AgencyHub /></div>}
        </section>
        {notices.length > 0 && <section className="taxora-notices" aria-label="Meddelanden">
          <h2>Meddelanden</h2>
          {notices.slice(0, 5).map(notice => <p key={notice.id}>{notice.message}</p>)}
        </section>}
      </>}
    </main>
  </div>;
}
