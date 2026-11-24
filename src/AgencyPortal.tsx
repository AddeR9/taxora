import { useCallback, useEffect, useState } from 'react';
import type { ReactNode } from 'react';
import { logout } from './authApi';
import type { AuthUser } from './authApi';
import { agencyApi } from './agencyApi';
import type {
  AgencyClient, AgencyClientReport, AgencyInboxItem, MyAgency, OutgoingCustomerInvitation
} from './agencyApi';
import { AgencyDocuments } from './AgencyDocuments';
import './dashboard.css';
import './agency-portal.css';

function messageOf(error: unknown): string {
  return error instanceof Error ? error.message : 'Ett okänt fel uppstod.';
}

function reportStatus(status: string): string {
  const names: Record<string, string> = {
    completed: 'Klar',
    completed_empty: 'Klar · 0 körningar',
    pending_review: 'Under kontroll',
    failed: 'Misslyckad'
  };
  return names[status] ?? 'Pågår';
}

/** A standalone accounting-firm workspace. Never loads taxi provider connections. */
export function AgencyPortal({ brand, user, onLogout }: {
  brand: ReactNode;
  user: AuthUser;
  onLogout: () => void;
}) {
  const [agencies, setAgencies] = useState<MyAgency[]>([]);
  const [inbox, setInbox] = useState<AgencyInboxItem[]>([]);
  const [clients, setClients] = useState<AgencyClient[]>([]);
  const [outgoing, setOutgoing] = useState<OutgoingCustomerInvitation[]>([]);
  const [firmName, setFirmName] = useState('');
  const [firmOrg, setFirmOrg] = useState('');
  const [inviteEmail, setInviteEmail] = useState('');
  const [activeClient, setActiveClient] = useState<string | null>(null);
  const [clientReports, setClientReports] = useState<AgencyClientReport[]>([]);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState('');
  const [error, setError] = useState('');

  const refresh = useCallback(async () => {
    const [mine, requests, customerList, invitations] = await Promise.all([
      agencyApi.mine(), agencyApi.inbox(), agencyApi.clients(), agencyApi.outgoing()
    ]);
    setAgencies(mine);
    setInbox(requests);
    setClients(customerList);
    setOutgoing(invitations);
    setActiveClient(previous => {
      if (previous && !customerList.some(client => client.userId === previous)) {
        setClientReports([]);
        return null;
      }
      return previous;
    });
  }, []);

  useEffect(() => {
    let mounted = true;
    refresh().catch((cause: unknown) => {
      if (mounted) setError(messageOf(cause));
    }).finally(() => { if (mounted) setLoading(false); });
    return () => { mounted = false; };
  }, [refresh]);

  const run = async (action: () => Promise<{ message: string }>, after?: () => void) => {
    setBusy(true);
    setNotice('');
    setError('');
    try {
      const result = await action();
      await refresh();
      setNotice(result.message);
      after?.();
    } catch (cause: unknown) {
      setError(messageOf(cause));
    } finally {
      setBusy(false);
    }
  };

  const openReports = async (customer: AgencyClient) => {
    setBusy(true);
    setError('');
    try {
      const reports = await agencyApi.reports(customer.userId);
      setActiveClient(customer.userId);
      setClientReports(reports);
    } catch (cause: unknown) {
      setError(messageOf(cause));
    } finally {
      setBusy(false);
    }
  };

  const signOut = async () => {
    setBusy(true);
    try {
      await logout();
      onLogout();
    } catch {
      setError('Kunde inte logga ut. Försök igen.');
      setBusy(false);
    }
  };

  const firm = agencies[0];

  return <div className="portal-shell agency-portal-shell">
    <header className="portal-header">
      <div className="portal-header-inner">
        {brand}
        <span className="portal-header-label">Byråportal</span>
        <button className="portal-signout" type="button" disabled={busy} onClick={() => void signOut()}>Logga ut</button>
      </div>
    </header>
    <main className="portal-main agency-portal-main">
      <span className="eyebrow">REDOVISNINGSBYRÅ</span>
      <h1>Byråöversikt</h1>
      <p className="portal-intro">{firm ? firm.name : 'Registrera din redovisningsbyrå för att komma igång.'}
        <span className="taxora-signed-in">Inloggad som <strong>{user.email}</strong></span>
      </p>
      {notice && <p className="portal-feedback" role="status">{notice}</p>}
      {error && <p className="portal-feedback portal-feedback-error" role="alert">{error}</p>}
      {loading ? <p className="taxora-loading">Hämtar byråuppgifter …</p> : <>
        {!firm ? <section className="agency-portal-panel" aria-labelledby="register-firm-title">
          <h2 id="register-firm-title">Registrera din redovisningsbyrå</h2>
          <p>Byrån kan ta emot kundförfrågningar direkt. Kataloglistning kräver separat granskning.</p>
          <form className="agency-form" onSubmit={event => {
            event.preventDefault();
            void run(() => agencyApi.create(firmName, firmOrg));
          }}>
            <label htmlFor="agency-create-name">Byråns namn</label>
            <input id="agency-create-name" required maxLength={160} value={firmName}
              placeholder="Exempel Redovisning AB" onChange={event => setFirmName(event.target.value)} />
            <label htmlFor="agency-create-org">Organisationsnummer</label>
            <input id="agency-create-org" required maxLength={24} value={firmOrg}
              placeholder="556123-4567" onChange={event => setFirmOrg(event.target.value)} />
            <button className="agency-primary" type="submit" disabled={busy}>Skapa byråprofil</button>
          </form>
        </section> : <>
          <div className="agency-portal-stats" aria-label="Byråns översikt">
            <div className="agency-portal-stat"><span>Mina taxikunder</span><strong>{clients.length}</strong></div>
            <div className="agency-portal-stat"><span>Nya förfrågningar</span><strong>{inbox.length}</strong></div>
            <div className="agency-portal-stat"><span>Skickade inbjudningar</span><strong>{outgoing.length}</strong></div>
          </div>
          <section className="agency-portal-panel" aria-labelledby="my-clients-title">
            <div className="agency-portal-section-heading">
              <div>
                <h2 id="my-clients-title">Mina taxikunder</h2>
                <p>Se bokföringsunderlag för företag som godkänt kopplingen.</p>
              </div>
            </div>
            {clients.length === 0 ? <p className="agency-portal-empty">Inga anslutna taxikunder ännu.</p> :
              <div className="agency-table-wrap"><table className="agency-table">
                <thead><tr><th>Kund</th><th>Underlag</th></tr></thead>
                <tbody>{clients.map(client => <tr key={client.userId}>
                  <td><strong>{client.organizationName}</strong>{client.contactName && <span className="agency-client-contact">{client.contactName}</span>}{client.organizationName !== client.email && <span className="agency-client-email">{client.email}</span>}</td>
                  <td><button type="button" className="portal-minor-action agency-small" disabled={busy}
                    onClick={() => void openReports(client)}>
                    {activeClient === client.userId ? 'Uppdatera underlag' : 'Visa underlag'}
                  </button></td>
                </tr>)}</tbody>
              </table></div>}
            {activeClient && <div className="agency-reports">
              <div className="agency-portal-section-heading">
                <h3>Underlag för {clients.find(client => client.userId === activeClient)?.organizationName}</h3>
                <button type="button" className="portal-minor-action agency-small"
                  onClick={() => { setActiveClient(null); setClientReports([]); }}>Stäng</button>
              </div>
              <h4>Månadsrapporter från redovisningscentral</h4>
              {clientReports.length === 0 ? <p className="agency-portal-empty">Kunden har inga rapporter ännu.</p> :
                <div className="agency-table-wrap"><table className="agency-table">
                  <thead><tr><th>Månad</th><th>Källa</th><th>Status</th></tr></thead>
                  <tbody>{clientReports.map(report => <tr key={report.id}>
                    <td>{new Date(report.period + 'T12:00:00').toLocaleDateString('sv-SE', { month: 'long', year: 'numeric' })}</td>
                    <td>{report.source === 'akarnet' ? 'Åkarnet' : report.source}</td>
                    <td>{reportStatus(report.status)}</td>
                  </tr>)}</tbody>
                </table></div>}
              {clients.find(c => c.userId === activeClient) && <AgencyDocuments key={activeClient} organizationId={clients.find(c => c.userId === activeClient)!.organizationId}/>}
            </div>}
          </section>
          <div className="agency-portal-columns">
            <section className="agency-portal-panel" aria-labelledby="inbox-heading">
              <h2 id="inbox-heading" className="agency-inbox-heading">Förfrågningar
                {inbox.length > 0 && <span className="agency-request-bell" role="img" aria-label={`${inbox.length} nya förfrågningar`}>
                  <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
                    <path d="M18 8a6 6 0 0 0-12 0c0 7-3 7-3 9h18c0-2-3-2-3-9" />
                    <path d="M10 21h4" />
                  </svg>
                  <span className="agency-request-bell-count" aria-hidden="true">{inbox.length}</span>
                </span>}
              </h2>
              <p>Taxiföretagare som vill ansluta din redovisningsbyrå.</p>
              {inbox.length === 0 ? <p className="agency-portal-empty">Inga nya förfrågningar.</p> :
                <div className="agency-table-wrap"><table className="agency-table">
                  <thead><tr><th>Kund</th><th>Åtgärd</th></tr></thead>
                  <tbody>{inbox.map(request => <tr key={request.id}>
                    <td>
                      <div className="agency-request-identity">
                        <strong>{request.companyName || request.contactName || request.customerEmail}</strong>
                        {request.companyName && request.contactName && <span className="agency-client-contact">{request.contactName}</span>}
                        {(request.companyName || request.contactName) && <span className="agency-client-email">{request.customerEmail}</span>}
                      </div>
                    </td>
                    <td><div className="agency-row-actions">
                      <button type="button" className="agency-primary agency-small" disabled={busy}
                        onClick={() => void run(() => agencyApi.accept(request.id, request.agencyId || firm.id))}>Acceptera</button>
                      <button type="button" className="portal-minor-action agency-small" disabled={busy}
                        onClick={() => void run(() => agencyApi.decline(request.id))}>Avböj</button>
                    </div></td>
                  </tr>)}</tbody>
                </table></div>}
            </section>
            <section className="agency-portal-panel" aria-labelledby="invite-heading">
              <h2 id="invite-heading">Bjud in taxiföretag</h2>
              <p>Skicka en inbjudan via e-post. Kunden måste själv logga in och godkänna innan rapporter delas.</p>
              <form className="agency-form" onSubmit={event => {
                event.preventDefault();
                void run(() => agencyApi.inviteCustomer(firm.id, inviteEmail), () => setInviteEmail(''));
              }}>
                <label htmlFor="agency-customer-email">Kundens e-postadress</label>
                <input id="agency-customer-email" type="email" autoComplete="off" required maxLength={254}
                  placeholder="foretag@exempel.se" value={inviteEmail}
                  onChange={event => setInviteEmail(event.target.value)} />
                <button type="submit" className="agency-primary" disabled={busy || !inviteEmail.trim()}>Skicka inbjudan</button>
              </form>
              {outgoing.length > 0 && <div className="agency-portal-outgoing">
                <h3>Väntar på kundens svar</h3>
                <div className="agency-table-wrap"><table className="agency-table">
                  <thead><tr><th>E-post</th><th>Åtgärd</th></tr></thead>
                  <tbody>{outgoing.map(invitation => <tr key={invitation.id}>
                    <td>{invitation.email}</td>
                    <td><button type="button" className="portal-minor-action agency-small" disabled={busy}
                      onClick={() => void run(() => agencyApi.cancelCustomerInvitation(invitation.id))}>Återkalla</button></td>
                  </tr>)}</tbody>
                </table></div>
              </div>}
            </section>
          </div>
          <p className="agency-portal-directory-note"><strong>{firm.name}</strong> · {firm.directoryStatus === 'approved'
            ? 'Godkänd för Taxoras byråkatalog'
            : 'Kataloggranskning pågår. Du kan redan bjuda in befintliga kunder.'}</p>
        </>}
      </>}
    </main>
  </div>;
}
