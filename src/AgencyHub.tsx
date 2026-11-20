import { useCallback, useEffect, useState } from 'react';
import { agencyApi } from './agencyApi';
import type { DirectoryAgency, AgencySelection, MyAgency, AgencyInboxItem, AgencyClient, AgencyClientReport } from './agencyApi';
import { usePortalLanguage } from './portalI18n';

type Tab = 'driver' | 'accountant';

export function AgencyHub() {
  const { language, t } = usePortalLanguage();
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
    refresh().catch((e: unknown) => { if (alive) setError(language === 'en' ? t('agency.unknownError') : messageOf(e)); })
      .finally(() => { if (alive) setLoading(false); });
    return () => { alive = false; };
  }, [refresh]);

  const run = async (action: () => Promise<{ message: string }>, after?: () => void) => {
    setBusy(true); setNotice(''); setError('');
    try { const result = await action(); await refresh(); setNotice(language === 'en' ? 'agency.actionDone' : result.message); after?.(); }
    catch (e: unknown) { setError(language === 'en' ? t('agency.unknownError') : messageOf(e)); }
    finally { setBusy(false); }
  };
  const openReports = async (client: AgencyClient) => {
    setBusy(true); setError('');
    try { const reports = await agencyApi.reports(client.userId); setActiveClient(client.userId); setClientReports(reports); }
    catch (e: unknown) { setError(language === 'en' ? t('agency.unknownError') : messageOf(e)); }
    finally { setBusy(false); }
  };

  return <section className="agency-hub" aria-label={t('agency.title')}>
    <div className="agency-heading">
      <div><span className="portal-step">{t('agency.step')}</span><h2>{t('agency.title')}</h2>
      <p>{t('agency.intro')}</p></div>
    </div>
    <div className="agency-tabs" role="tablist" aria-label={t('agency.view')}>
      <button role="tab" aria-selected={tab === 'driver'} className={tab === 'driver' ? 'active' : ''} onClick={() => { setTab('driver'); setNotice(''); setError(''); }}>{t('agency.driver')}</button>
      <button role="tab" aria-selected={tab === 'accountant'} className={tab === 'accountant' ? 'active' : ''} onClick={() => { setTab('accountant'); setNotice(''); setError(''); }}>{t('agency.accountant')}</button>
    </div>
    {notice && <div className="agency-alert" role="status">{language === 'en' ? t('agency.actionDone') : notice}</div>}
    {error && <div className="agency-alert agency-error" role="alert">{error}</div>}
    {loading ? <div className="agency-body"><p>{t('agency.loading')}</p></div> : tab === 'driver' ?
      <div className="agency-body">
        {selection.status === 'none' ? <>
          <h3>{t('agency.choose')}</h3>
          <p className="portal-muted">{t('agency.chooseDesc')}</p>
          <label htmlFor="taxora-agency-select">{t('agency.title')}</label>
          <select id="taxora-agency-select" value={selectedAgency} onChange={e => setSelectedAgency(e.target.value)}>
            <option value="">{t('agency.selectPlaceholder')}</option>
            {directory.map(agency => <option key={agency.id} value={agency.id}>{agency.name}</option>)}
          </select>
          {directory.length === 0 && <p className="portal-muted">{t('agency.noneInDirectory')}</p>}
          <button className="agency-primary" type="button" disabled={!selectedAgency || busy}
            onClick={() => run(() => agencyApi.select(selectedAgency))}>{t('agency.sendRequest')}</button>
          <div className="agency-separator">{t('agency.missing')}</div>
          <button className="portal-minor-action" type="button" onClick={() => setShowInvite(v => !v)} aria-expanded={showInvite}>
            {showInvite ? t('agency.hideInvite') : t('agency.inviteByEmail')}
          </button>
          {showInvite && <form className="agency-form" onSubmit={e => { e.preventDefault(); void run(() => agencyApi.invite(email), () => setEmail('')); }}>
            <label htmlFor="taxora-accountant-email">{t('agency.accountantEmail')}</label>
            <input id="taxora-accountant-email" type="email" required placeholder="ekonom@byra.se" autoComplete="email" value={email} onChange={e => setEmail(e.target.value)} />
            <button type="submit" className="agency-primary" disabled={busy || !email.trim()}>{t('agency.sendInvite')}</button>
          </form>}
        </> : <div className="agency-current">
          <span className="portal-step">{t('agency.current')}</span>
          <h3>{selection.agencyName || selection.invitedEmail || t('agency.title')}</h3>
          <p><strong>{t('agency.status')}:</strong> {selection.status === 'active' ? t('agency.connectedStatus') : t('agency.awaitingApproval')}</p>
          <p className="portal-muted">{selection.status === 'active'
            ? t('agency.currentActiveDesc')
            : t('agency.currentPendingDesc')}</p>
          <button type="button" className="portal-minor-action" disabled={busy}
            onClick={() => { if (window.confirm(t('agency.confirmRevoke'))) void run(agencyApi.revoke); }}>
            {selection.status === 'active' ? t('agency.revoke') : t('agency.cancelRequest')}
          </button>
        </div>}
      </div>
    : <div className="agency-body">
        <h3>{t('agency.portal')}</h3>
        <p className="portal-muted">{t('agency.portalIntro')}</p>
        {agencies.length === 0 ? <form className="agency-form agency-create" onSubmit={e => { e.preventDefault(); void run(() => agencyApi.create(firmName, firmOrg)); }}>
          <h4>{t('agency.register')}</h4>
          <label htmlFor="agency-firm-name">{t('agency.firmName')}</label>
          <input id="agency-firm-name" placeholder={language === 'sv' ? 'Exempel Redovisning AB' : 'Example Accounting Ltd'} required maxLength={160} value={firmName} onChange={e => setFirmName(e.target.value)}/>
          <label htmlFor="agency-orgnr">{t('agency.organizationNumber')}</label>
          <input id="agency-orgnr" placeholder="556123-4567" required maxLength={24} value={firmOrg} onChange={e => setFirmOrg(e.target.value)}/>
          <button type="submit" className="agency-primary" disabled={busy}>{t('agency.create')}</button>
          <p className="portal-muted">{t('agency.registrationNote')}</p>
        </form> : <div className="agency-myfirm">
          <strong>{agencies[0].name}</strong><span>{agencies[0].directoryStatus === 'approved' ? t('agency.listed') : t('agency.review')}</span>
        </div>}
        <div className="agency-section-divider" />
        <h4>{t('agency.requests')} <span className="agency-count">{inbox.length}</span></h4>
        {inbox.length === 0 ? <p className="portal-muted">{t('agency.noRequests')}</p> :
          <div className="agency-table-wrap"><table className="agency-table"><thead><tr><th>{t('agency.customer')}</th><th>{t('agency.type')}</th><th>{t('agency.action')}</th></tr></thead><tbody>
            {inbox.map(req => <tr key={req.id}><td>{req.customerEmail}</td><td>{req.status === 'pending_email' ? t('agency.emailInvite') : t('agency.directoryChoice')}</td><td>
              <div className="agency-row-actions">
                <button type="button" className="agency-primary agency-small" disabled={busy || agencies.length === 0} onClick={() => run(() => agencyApi.accept(req.id, req.agencyId || agencies[0].id))}>{t('agency.accept')}</button>
                <button type="button" className="portal-minor-action agency-small" disabled={busy} onClick={() => run(() => agencyApi.decline(req.id))}>{t('agency.decline')}</button>
              </div>
            </td></tr>)}
          </tbody></table></div>}
        {inbox.length > 0 && agencies.length === 0 && <p className="portal-muted">{t('agency.createFirst')}</p>}
        <div className="agency-section-divider" />
        <h4>{t('agency.customers')} <span className="agency-count">{clients.length}</span></h4>
        {clients.length === 0 ? <p className="portal-muted">{t('agency.noCustomers')}</p> :
          <div className="agency-table-wrap"><table className="agency-table"><thead><tr><th>{t('agency.customer')}</th><th>Rapporter</th></tr></thead><tbody>
            {clients.map(client => <tr key={client.userId}><td>{client.email}</td><td><button className="portal-minor-action agency-small" disabled={busy} onClick={() => void openReports(client)}>{t('agency.viewReports')}</button></td></tr>)}
          </tbody></table></div>}
        {activeClient && <div className="agency-reports">
          <h4>{t('agency.reportsFor')} {clients.find(x => x.userId === activeClient)?.email}</h4>
          {clientReports.length === 0 ? <p className="portal-muted">{t('agency.noReports')}</p> :
            <div className="agency-table-wrap"><table className="agency-table"><thead><tr><th>{t('agency.period')}</th><th>{t('agency.source')}</th><th>{t('agency.status')}</th></tr></thead><tbody>
            {clientReports.map(r => <tr key={r.id}><td>{r.period}</td><td>{r.source}</td><td>{r.status}</td></tr>)}
            </tbody></table></div>}
        </div>}
      </div>}
  </section>;
}
function messageOf(error: unknown) { return error instanceof Error ? error.message : 'Ett okänt fel uppstod.'; }
