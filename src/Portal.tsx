import { PushSettings } from './PushSettings';
import { disconnectPush } from './pushApi';
import { InstallAppButton } from './InstallAppButton';
import { useEffect, useState } from 'react';
import type { ReactNode } from 'react';
import { CustomerAgencyManager } from './CustomerAgencyManager';
import { agencyApi } from './agencyApi';
import type { AgencySelection } from './agencyApi';
import { logout } from './authApi';
import { AccountProfileCard } from './AccountProfileCard';
import { ReportingCenterCard } from './ReportingCenterCard';
import type { AuthUser } from './authApi';
import { getReports, getNotices } from './connectionApi';
import type { Report, Notice } from './connectionApi';
import { MonthlyReports, StatusChip, reportStatus } from './MonthlyReports';
import './dashboard.css';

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
      <div className="portal-header-actions"><InstallAppButton /><button type="button" className="portal-signout" onClick={signOut} disabled={pending}>Logga ut</button></div>
    </div></header>
    <main className="portal-main taxora-dashboard">
      <span className="eyebrow">MIN ÖVERSIKT</span>
      <h1>Översikt</h1>
      <p className="portal-intro">Ditt Taxora-konto och bokföringsunderlag samlat på ett ställe.<br/>
        <span className="taxora-signed-in">Inloggad som <strong>{user.email}</strong></span>
      </p>
      {message && <p className="portal-feedback" role="status">{message}</p>}
      {error && <p className="portal-feedback portal-feedback-error" role="alert">{error}</p>}
      {loading ? <p className="taxora-loading">Hämtar kontouppgifter …</p> : <>
        <div className="portal-panels taxora-summary-cards">
          <AccountProfileCard email={user.email}/>
          <ReportingCenterCard busy={pending}/>
          <section className="portal-panel">
            <span className="portal-step">03 · RAPPORTER</span>
            <h2>Dina bokföringsunderlag</h2>
            <StatusChip status={latestReportStatus}/>
            <p className="portal-muted">Senast avslutade månad: {latestClosed.toLocaleDateString('sv-SE', { month: 'long', year: 'numeric' })}</p>
          </section>
        </div>


        <div className="taxora-dashboard-grid">
          <MonthlyReports reports={reports} onReportsChanged={async () => setReports(await getReports())}/>

        </div>

        <PushSettings />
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
