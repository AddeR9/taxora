import { useCallback, useEffect, useState } from 'react';
import { agencyApi } from './agencyApi';
import type { DirectoryAgency, AgencySelection, MyAgency, AgencyInboxItem, AgencyClient, AgencyClientReport } from './agencyApi';

type Tab = 'driver' | 'accountant';

export function AgencyHub() {
  const [tab, setTab] = useState<Tab>('driver');
  const [directory, setDirectory] = useState<DirectoryAgency[]>([]);
  const [selection, setSelection] = useState<AgencySelection>({ status: 'none' });
  const [agencies, setAgencies] = useState<MyAgency[]>([]);
  const [inbox, setInbox] = useState<AgencyInboxItem[]>([]);
  const [clients, setClients] = useState<AgencyClient[]>([]);
  const [selectedAgency, setSelectedAgency] = useState('');
  const [email, setEmail] = useState('');
  const [showInvite, setShowInvite] = useState(false);
  const [firmName, setFirmName] = useState('');
  const [firmOrg, setFirmOrg] = useState('');
  const [activeClient, setActiveClient] = useState<string | null>(null);
  const [clientReports, setClientReports] = useState<AgencyClientReport[]>([]);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState('');
  const [error, setError] = useState('');

  const refresh = useCallback(async () => {
    const [firms, current, mine, requests, customerList] = await Promise.all([
      agencyApi.directory(), agencyApi.selection(), agencyApi.mine(), agencyApi.inbox(), agencyApi.clients()
    ]);
    setDirectory(firms); setSelection(current); setAgencies(mine); setInbox(requests); setClients(customerList);
    setActiveClient(prev => {
      if (prev && !customerList.some(c => c.userId === prev)) { setClientReports([]); return null; }
      return prev;
    });
  }, []);

  useEffect(() => {
    let alive = true;
    // All actions are from this component's own authenticated session.
    refresh().catch((e: unknown) => { if (alive) setError(messageOf(e)); })
      .finally(() => { if (alive) setLoading(false); });
    return () => { alive = false; };
  }, [refresh]);

  const run = async (action: () => Promise<{ message: string }>, after?: () => void) => {
    setBusy(true); setNotice(''); setError('');
    try { const result = await action(); await refresh(); setNotice(result.message); after?.(); }
    catch (e: unknown) { setError(messageOf(e)); }
    finally { setBusy(false); }
  };
  const openReports = async (client: AgencyClient) => {
    setBusy(true); setError('');
    try { const reports = await agencyApi.reports(client.userId); setActiveClient(client.userId); setClientReports(reports); }
    catch (e: unknown) { setError(messageOf(e)); }
    finally { setBusy(false); }
  };

  return <section className="agency-hub" aria-label="Redovisningsbyrå">
    <div className="agency-heading">
      <div><span className="portal-step">04 · REDOVISNING</span><h2>Redovisningsbyrå</h2>
      <p>Få underlagen till rätt redovisningsekonom – utan mejl fram och tillbaka.</p></div>
    </div>
    <div className="agency-tabs" role="tablist" aria-label="Välj portalvy">
      <button role="tab" aria-selected={tab === 'driver'} className={tab === 'driver' ? 'active' : ''} onClick={() => { setTab('driver'); setNotice(''); setError(''); }}>För taxiföretagare</button>
      <button role="tab" aria-selected={tab === 'accountant'} className={tab === 'accountant' ? 'active' : ''} onClick={() => { setTab('accountant'); setNotice(''); setError(''); }}>För redovisningsbyråer</button>
    </div>
    {notice && <div className="agency-alert" role="status">{notice}</div>}
    {error && <div className="agency-alert agency-error" role="alert">{error}</div>}
    {loading ? <div className="agency-body"><p>Hämtar redovisningsuppgifter …</p></div> : tab === 'driver' ?
      <div className="agency-body">
        {selection.status === 'none' ? <>
          <h3>Välj din redovisningsbyrå</h3>
          <p className="portal-muted">Välj en ansluten byrå. Byrån får en förfrågan och behöver godkänna den innan något bokföringsunderlag kan delas.</p>
          <label htmlFor="taxora-agency-select">Redovisningsbyrå</label>
          <select id="taxora-agency-select" value={selectedAgency} onChange={e => setSelectedAgency(e.target.value)}>
            <option value="">Välj redovisningsbyrå …</option>
            {directory.map(agency => <option key={agency.id} value={agency.id}>{agency.name}</option>)}
          </select>
          {directory.length === 0 && <p className="portal-muted">Inga verifierade redovisningsbyråer finns i katalogen ännu. Bjud in din ekonom nedan.</p>}
          <button className="agency-primary" type="button" disabled={!selectedAgency || busy}
            onClick={() => run(() => agencyApi.select(selectedAgency))}>Skicka förfrågan</button>
          <div className="agency-separator">Hittar du inte din redovisningsbyrå?</div>
          <button className="portal-minor-action" type="button" onClick={() => setShowInvite(v => !v)} aria-expanded={showInvite}>
            {showInvite ? 'Dölj inbjudan' : 'Bjud in med e-postadress'}
          </button>
          {showInvite && <form className="agency-form" onSubmit={e => { e.preventDefault(); void run(() => agencyApi.invite(email), () => setEmail('')); }}>
            <label htmlFor="taxora-accountant-email">Din redovisningsekonoms e-postadress</label>
            <input id="taxora-accountant-email" type="email" required placeholder="ekonom@byra.se" autoComplete="email" value={email} onChange={e => setEmail(e.target.value)} />
            <button type="submit" className="agency-primary" disabled={busy || !email.trim()}>Skicka inbjudan</button>
          </form>}
        </> : <div className="agency-current">
          <span className="portal-step">NUVARANDE KOPPLING</span>
          <h3>{selection.agencyName || selection.invitedEmail || 'Redovisningsbyrå'}</h3>
          <p><strong>Status:</strong> {selection.status === 'active' ? 'Ansluten – byrån har åtkomst' : 'Inväntar godkännande'}</p>
          <p className="portal-muted">{selection.status === 'active'
            ? 'Din redovisningsbyrå kan se dina bokföringsrapporter i sin Taxora-portal.'
            : 'Inga rapporter delas innan mottagaren accepterat förfrågan.'}</p>
          <button type="button" className="portal-minor-action" disabled={busy}
            onClick={() => { if (window.confirm('Vill du ta bort redovisningsbyråns åtkomst eller avbryta förfrågan?')) void run(agencyApi.revoke); }}>
            {selection.status === 'active' ? 'Återkalla åtkomst' : 'Avbryt förfrågan'}
          </button>
        </div>}
      </div>
    : <div className="agency-body">
        <h3>Redovisningsportal</h3>
        <p className="portal-muted">Ett Taxora-konto räcker. Här ser du de kunder som valt din byrå och vilka förfrågningar som väntar.</p>
        {agencies.length === 0 ? <form className="agency-form agency-create" onSubmit={e => { e.preventDefault(); void run(() => agencyApi.create(firmName, firmOrg)); }}>
          <h4>Registrera din redovisningsbyrå</h4>
          <label htmlFor="agency-firm-name">Byråns namn</label>
          <input id="agency-firm-name" placeholder="Exempel Redovisning AB" required maxLength={160} value={firmName} onChange={e => setFirmName(e.target.value)}/>
          <label htmlFor="agency-orgnr">Organisationsnummer</label>
          <input id="agency-orgnr" placeholder="556123-4567" required maxLength={24} value={firmOrg} onChange={e => setFirmOrg(e.target.value)}/>
          <button type="submit" className="agency-primary" disabled={busy}>Skapa byråprofil</button>
          <p className="portal-muted">Profilen kan ta emot inbjudningar direkt. Katalogvisning kräver separat granskning.</p>
        </form> : <div className="agency-myfirm">
          <strong>{agencies[0].name}</strong><span>{agencies[0].directoryStatus === 'approved' ? 'Listad byrå' : 'Väntar på kataloggranskning'}</span>
        </div>}
        <div className="agency-section-divider" />
        <h4>Förfrågningar <span className="agency-count">{inbox.length}</span></h4>
        {inbox.length === 0 ? <p className="portal-muted">Inga nya förfrågningar.</p> :
          <div className="agency-table-wrap"><table className="agency-table"><thead><tr><th>Kund</th><th>Typ</th><th>Åtgärd</th></tr></thead><tbody>
            {inbox.map(req => <tr key={req.id}><td>{req.customerEmail}</td><td>{req.status === 'pending_email' ? 'E-postinbjudan' : 'Vald via katalog'}</td><td>
              <div className="agency-row-actions">
                <button type="button" className="agency-primary agency-small" disabled={busy || agencies.length === 0} onClick={() => run(() => agencyApi.accept(req.id, req.agencyId || agencies[0].id))}>Acceptera</button>
                <button type="button" className="portal-minor-action agency-small" disabled={busy} onClick={() => run(() => agencyApi.decline(req.id))}>Avböj</button>
              </div>
            </td></tr>)}
          </tbody></table></div>}
        {inbox.length > 0 && agencies.length === 0 && <p className="portal-muted">Skapa först en byråprofil för att kunna acceptera inbjudningar.</p>}
        <div className="agency-section-divider" />
        <h4>Mina taxikunder <span className="agency-count">{clients.length}</span></h4>
        {clients.length === 0 ? <p className="portal-muted">Inga anslutna kunder ännu. När en förfrågan accepteras visas kunden här.</p> :
          <div className="agency-table-wrap"><table className="agency-table"><thead><tr><th>Kund</th><th>Rapporter</th></tr></thead><tbody>
            {clients.map(client => <tr key={client.userId}><td>{client.email}</td><td><button className="portal-minor-action agency-small" disabled={busy} onClick={() => void openReports(client)}>Visa underlag</button></td></tr>)}
          </tbody></table></div>}
        {activeClient && <div className="agency-reports">
          <h4>Rapporter för {clients.find(x => x.userId === activeClient)?.email}</h4>
          {clientReports.length === 0 ? <p className="portal-muted">Inga bokföringsunderlag har skapats ännu. Åkarnet-exporten är fortfarande under utveckling.</p> :
            <div className="agency-table-wrap"><table className="agency-table"><thead><tr><th>Period</th><th>Källa</th><th>Status</th></tr></thead><tbody>
            {clientReports.map(r => <tr key={r.id}><td>{r.period}</td><td>{r.source}</td><td>{r.status}</td></tr>)}
            </tbody></table></div>}
        </div>}
      </div>}
  </section>;
}
function messageOf(error: unknown) { return error instanceof Error ? error.message : 'Ett okänt fel uppstod.'; }
