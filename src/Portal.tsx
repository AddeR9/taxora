import { useEffect, useState } from 'react';
import { AgencyHub } from './AgencyHub';
import type { ReactNode } from 'react';
import { logout, startGoogleLink } from './authApi';
import type { AuthUser } from './authApi';
import { getConnection, getReports, getNotices, requestAkarnet } from './connectionApi';
import type { AkarnetState, Report, Notice } from './connectionApi';

export function Portal({ brand, user, onLogout }: { brand: ReactNode; user: AuthUser; onLogout: () => void }) {
  const [pending, setPending] = useState(false);
  const [message, setMessage] = useState('');
  const [error, setError] = useState('');
  const [connection, setConnection] = useState<AkarnetState | null>(null);
  const [reports, setReports] = useState<Report[]>([]);
  const [notices, setNotices] = useState<Notice[]>([]);
  const [loading, setLoading] = useState(true);
  useEffect(() => {
    const params = new URLSearchParams(location.search);
    const link = params.get('link');
    if (link === 'success') setMessage('Google-kontot har kopplats till Taxora.');
    else if (link) setError('Google-kontot kunde inte kopplas. Kontrollera din verifierade e-postadress.');
    if (link) history.replaceState({}, '', '/portal');
    let alive = true;
    Promise.all([getConnection(), getReports(), getNotices()])
      .then(([conn, reportList, noticeList]) => { if (alive) { setConnection(conn); setReports(reportList); setNotices(noticeList); } })
      .catch((e: unknown) => { if (alive) setError(e instanceof Error ? e.message : 'Kunde inte läsa portaluppgifter.'); })
      .finally(() => { if (alive) setLoading(false); });
    return () => { alive = false; };
  }, []);
  const connect = async () => {
    setPending(true); setMessage(''); setError('');
    try {
      const response = await requestAkarnet();
      setMessage(response.message);
      setConnection(await getConnection());
    } catch (e: unknown) { setError(e instanceof Error ? e.message : 'Kunde inte starta anslutningen.'); }
    finally { setPending(false); }
  };
  const signOut = async () => {
    setPending(true); setError('');
    try { await logout(); onLogout(); }
    catch { setError('Kunde inte logga ut. Försök igen.'); }
    finally { setPending(false); }
  };
  return <div className="portal-shell">
    <header className="portal-header"><div className="portal-header-inner">
      {brand}<span className="portal-header-label">Kundportal</span>
      <button type="button" className="portal-signout" onClick={signOut} disabled={pending}>Logga ut</button>
    </div></header>
    <main className="portal-main">
      <span className="eyebrow">MIN ÖVERSIKT</span>
      <h1>Välkommen till Taxora</h1>
      <p className="portal-intro">Inloggad som <strong>{user.email}</strong>.</p>
      {message && <p className="portal-feedback" role="status">{message}</p>}
      {error && <p className="portal-feedback portal-feedback-error" role="alert">{error}</p>}
      {loading ? <p>Hämtar kontouppgifter …</p> : <>
        <div className="portal-panels">
          <section className="portal-panel"><span className="portal-step">01 · KONTO</span>
            <h2>Ditt Taxora-konto</h2><p>E-postadressen är verifierad.</p>
            <p className="portal-muted">Google: {user.googleLinked ? 'Kopplat' : 'Inte kopplat'}</p>
            {!user.googleLinked && <button type="button" className="portal-minor-action" onClick={startGoogleLink}>Koppla Google</button>}
          </section>
          <section className="portal-panel"><span className="portal-step">02 · ÅKARNET</span>
            <h2>Din Åkarnet-koppling</h2>
            <p>Status: <strong>{connection?.status === 'connected' ? 'Ansluten' : connection?.status === 'pending_auth' ? 'Väntar på inloggning' : connection?.status === 'reauth_required' ? 'Återautentisering krävs' : 'Inte ansluten'}</strong></p>
            <p className="portal-muted">Du loggar själv in med ditt Åkarnet-konto. Taxora sparar högst en koppling per användare och håller exporter separerade.</p>
            {!connection?.connected && connection?.status !== 'pending_auth' && <button type="button" className="portal-minor-action" onClick={connect} disabled={pending}>Förbered Åkarnet-anslutning</button>}
            {connection?.status === 'pending_auth' && <p className="portal-muted">Själva inloggningsfönstret byggs när vi har verifierat Åkarnets riktiga inloggningsflöde.</p>}
          </section>
          <section className="portal-panel"><span className="portal-step">03 · RAPPORTER</span>
            <h2>Dina bokföringsunderlag</h2>
            {reports.length ? <p>{reports.length} rapporter finns tillgängliga.</p> : <p>Inga rapporter ännu. Hämtningen aktiveras när Åkarnet-integrationen är klar.</p>}
            <p className="portal-muted">Månadsrapporter och notiser tillhör alltid ditt Taxora-konto.</p>
          </section>
        </div>
        <AgencyHub />
        <div className="portal-info"><strong>Notiser:</strong> {notices.length ? notices.map(n => n.message).join(' · ') : 'Inga nya meddelanden.'}</div>
        <div className="portal-info"><strong>Säkerhet:</strong> Kontot är separat från Åkarnet. Vi tillåter inte att en redan bunden Åkarnet-identitet tyst byts mot en annan. Funktionen för att autentisera i Åkarnet är ännu inte implementerad.</div>
      </>}
    </main>
  </div>;
}
