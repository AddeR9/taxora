import { disconnectPush } from '@/features/push/pushApi';
import { usePushSettings } from '@/features/push/PushSettings';
import { AgencyNoticeList, AgencyNoticeSettings, useAgencyNotices } from '@/features/agency-portal/AgencyNotifications';
import type { AgencyNotice } from '@/features/agency-portal/agencyApi';
import { InstallAppButton } from '@/features/push/InstallAppButton';
import { useCallback, useEffect, useRef, useState } from 'react';
import type { ReactNode } from 'react';
import { logout } from '@/features/auth/authApi';
import type { AuthUser } from '@/features/auth/authApi';
import { agencyApi } from '@/features/agency-portal/agencyApi';
import type {
  AgencyClient, AgencyInboxItem, MyAgency, OutgoingCustomerInvitation
} from '@/features/agency-portal/agencyApi';
import { AgencyDocuments } from '@/features/agency-portal/AgencyDocuments';
import { AgencyReviewQueue, defaultQueueFilters } from '@/features/agency-portal/AgencyReviewQueue';
import { AgencyQueueReviewSession } from '@/features/agency-portal/AgencyQueueReviewSession';
import type { QueueFilters } from '@/features/agency-portal/AgencyReviewQueue';
import type { ReviewQueueRow } from '@/features/agency-portal/agencyApi';
import { AgencyMonthlyRegister, agencyMonths, agencyMonthLabel } from '@/features/agency-portal/AgencyMonthlyRegister';
import type { CustomerFilter } from '@/features/agency-portal/AgencyMonthlyRegister';
import { AccountProfileCard } from '@/features/onboarding/AccountProfileCard';
import type { AccountProfile } from '@/features/onboarding/accountHubApi';
import '@/shared/ui/dashboard.css';
import '@/features/agency-portal/agency-portal.css';
import '@/shared/ui/portal-menu.css';

type Workspace = 'overview' | 'clients' | 'review' | 'requests' | 'invitations';
type MenuPanel = 'menu' | 'account' | 'firm' | 'support' | 'notifications' | 'notice-settings';
const workspaceEntries: { id: Workspace; label: string; icon: string }[] = [
  {id:'overview',label:'Översikt',icon:'overview'},
  {id:'clients',label:'Mina kunder',icon:'clients'},
  {id:'review',label:'Att granska',icon:'review'},
  {id:'requests',label:'Förfrågningar',icon:'bell'},
  {id:'invitations',label:'Inbjudningar',icon:'send'},
];

function messageOf(error: unknown): string {
  return error instanceof Error ? error.message : 'Ett okänt fel uppstod.';
}

/** A standalone accounting-firm workspace. Never loads taxi provider connections. */
export function AgencyPortal({ brand, user, onLogout, initialProfile }: {
  brand: ReactNode;
  user: AuthUser;
  onLogout: () => void;
  initialProfile: AccountProfile;
}) {
  const [agencies, setAgencies] = useState<MyAgency[]>([]);
  const [inbox, setInbox] = useState<AgencyInboxItem[]>([]);
  const [clients, setClients] = useState<AgencyClient[]>([]);
  const [outgoing, setOutgoing] = useState<OutgoingCustomerInvitation[]>([]);
  const [firmName, setFirmName] = useState(initialProfile.companyName);
  const [firmOrg, setFirmOrg] = useState(initialProfile.organizationNumber ?? '');
  const [inviteEmail, setInviteEmail] = useState('');
  const [activeClient, setActiveClient] = useState<string | null>(null);
  const [queueFilters,setQueueFilters]=useState<QueueFilters>(defaultQueueFilters);
  const [queueTarget,setQueueTarget]=useState<ReviewQueueRow|null>(null);
  const [queueTotal,setQueueTotal]=useState(0);
  const [reviewBusy,setReviewBusy]=useState(false);
  const [queueRevision,setQueueRevision]=useState(0);
  const queueChanged=useCallback(()=>setQueueRevision(v=>v+1),[]);
  const [queueCount,setQueueCount]=useState<number|null>(null);
  const [month,setMonth] = useState(()=>agencyMonths()[0]);
  const [query,setQuery] = useState('');
  const [filter,setFilter] = useState<CustomerFilter>('all');
  const [workspace, setWorkspace] = useState<Workspace>('overview');
  const [menuPanel, setMenuPanel] = useState<MenuPanel>('menu');
  const dialog = useRef<HTMLDialogElement>(null);
  const mainHeading = useRef<HTMLHeadingElement>(null);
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

  const closeMenu = () => dialog.current?.close();
  const openMenu = (panel: MenuPanel = 'menu') => {
    setMenuPanel(panel);
    if (!dialog.current?.open) dialog.current?.showModal();
  };
  const navigate = (next: Workspace) => {
    if(reviewBusy)return;
    setWorkspace(next);
    setActiveClient(null);
    setQueueTarget(null);
    closeMenu();
    requestAnimationFrame(() => mainHeading.current?.focus());
  };

  const openReports = (customer: AgencyClient) => {
    setWorkspace('clients');
    setQueueTarget(null);
    setError('');
    setActiveClient(customer.userId);
    requestAnimationFrame(() => mainHeading.current?.focus());
  };

  const openQueueRow=(row:ReviewQueueRow,total:number)=>{
    setQueueTotal(total);
    setQueueTarget(row);
    setWorkspace('review');
    setError('');
    requestAnimationFrame(()=>mainHeading.current?.focus());
  };
  const signOut = async () => {
    if(reviewBusy)return;
    setBusy(true);
    try {
      await disconnectPush();
      await logout();
      onLogout();
    } catch {
      setError('Kunde inte logga ut. Försök igen.');
      setBusy(false);
    }
  };

  const firm = agencies[0];
  const push=usePushSettings(user.id);
  const notices=useAgencyNotices(!!firm);
  const openNotice=(n:AgencyNotice)=>{
    if(reviewBusy)return;
    if(n.kind==='request'){navigate('requests');void refresh().catch(()=>{});return;}
    const client=clients.find(c=>c.organizationId===n.organizationId);
    if(!client){navigate('clients');void refresh().catch(()=>{});return;}
    if(n.kind==='report'&&n.period){setMonth(n.period.slice(0,7));openReports(client);closeMenu();return;}
    setQueueFilters({...defaultQueueFilters,search:client.email});navigate('review');
  };
  useEffect(()=>{if(firm&&new URLSearchParams(window.location.search).get('notices')==='1'){setMenuPanel('notifications');dialog.current?.showModal();window.history.replaceState(null,'',window.location.pathname);}},[firm?.id]);

  useEffect(()=>{
    if(!firm){setQueueCount(null);return;}
    let active=true;
    const refreshCount=()=>{void agencyApi.reviewQueue('all','all','',0)
      .then(data=>{if(active)setQueueCount(data.summary.documents+data.summary.report);})
      .catch(()=>{if(active)setQueueCount(null);});};
    refreshCount();
    const timer=window.setInterval(refreshCount,60000);
    return()=>{active=false;window.clearInterval(timer);};
  },[firm?.id,workspace,queueTarget,activeClient,clients,queueRevision]);
  const selectedClient = clients.find(client => client.userId === activeClient);
  const heading = !firm ? 'Byråöversikt' : selectedClient && workspace === 'clients' ? selectedClient.organizationName : workspace === 'review' && queueTarget ? (queueTarget.kind==='report'?queueTarget.customerName:'Granska underlag') : workspace === 'overview' ? 'Byråöversikt' : workspaceEntries.find(item => item.id === workspace)?.label;
  const menuHeading = {menu:'Meny',account:'Kontouppgifter',firm:'Byråuppgifter',support:'Hjälp och support',notifications:'Notiser','notice-settings':'Notisinställningar'}[menuPanel];
  const navItems = workspaceEntries.map(item => <button key={item.id} type="button" className="agency-workspace-link" disabled={reviewBusy} aria-current={workspace === item.id ? 'page' : undefined} onClick={() => navigate(item.id)}><AgencyIcon name={item.icon}/><span>{item.label}</span>{item.id==='requests'&&inbox.length>0&&<span className="agency-workspace-count">{inbox.length}</span>}{item.id==='review'&&queueCount!==null&&queueCount>0&&<span className="agency-workspace-count">{queueCount}</span>}</button>);

  return <div className="portal-shell agency-portal-shell agency-workspace">
    <header className="portal-header">
      <div className="portal-header-inner">
        {brand}
        <span className="portal-header-label">Byråportal</span>
        <div className="portal-header-actions taxora-header-tools">
          {firm&&<button type="button" className="taxora-header-icon" aria-label={'Notiser ('+(notices.unreadCount??'okänt antal')+' olästa)'} aria-haspopup="dialog" disabled={reviewBusy} onClick={()=>openMenu('notifications')}><AgencyIcon name="bell"/>{!!notices.unreadCount&&<span className="taxora-unread" aria-hidden="true">{notices.unreadCount>99?'99+':notices.unreadCount}</span>}</button>}
          <button type="button" className="taxora-header-icon" aria-label="Öppna meny" aria-haspopup="dialog" onClick={()=>openMenu()}><AgencyIcon name="menu"/></button>
        </div>
      </div>
    </header>
    <div className="agency-workspace-layout">
      {firm&&<aside className="agency-workspace-sidebar">
        <div className="agency-workspace-firm"><span className="taxora-menu-avatar"><AgencyIcon name="agency"/></span><div><strong>{firm.name}</strong><small>Redovisningsbyrå</small></div></div>
        <nav aria-label="Arbetsyta" className="agency-workspace-nav"><span className="agency-workspace-nav-label">ARBETSYTA</span>{navItems}</nav>
        <div className="agency-workspace-sidebar-footer"><button type="button" className="agency-workspace-link" onClick={()=>openMenu('account')}><AgencyIcon name="account"/><span>Kontouppgifter</span></button><button type="button" className="agency-workspace-link" onClick={()=>openMenu('firm')}><AgencyIcon name="agency"/><span>Byråuppgifter</span></button></div>
      </aside>}
      <main className="portal-main agency-portal-main agency-workspace-main">
        <span className="eyebrow">REDOVISNINGSBYRÅ</span>
        {selectedClient&&workspace==='clients'&&<button type="button" className="agency-workspace-back" onClick={()=>navigate('clients')}><AgencyIcon name="back"/> Alla kunder</button>}
        {workspace==='review'&&queueTarget&&<button type="button" className="agency-workspace-back" disabled={reviewBusy} onClick={()=>navigate('review')}><AgencyIcon name="back"/> Tillbaka till granskningskön</button>}
        <h1 ref={mainHeading} tabIndex={-1}>{heading}</h1>
        <p className="portal-intro">{selectedClient&&workspace==='clients'?'Bokföringsunderlag och granskning · '+agencyMonthLabel(month):firm?firm.name:'Registrera din redovisningsbyrå för att komma igång.'}</p>
        {notice&&<p className="portal-feedback" role="status">{notice}</p>}
        {error&&<p className="portal-feedback portal-feedback-error" role="alert">{error}</p>}
        {loading ? <p className="taxora-loading" role="status">Hämtar byråuppgifter …</p> : !firm ? <section className="agency-portal-panel" aria-labelledby="register-firm-title">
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
          {(workspace==='overview'||workspace==='clients')&&!selectedClient&&<AgencyMonthlyRegister clients={clients} month={month} onMonth={setMonth} query={query} onQuery={setQuery} filter={filter} onFilter={setFilter} preview={workspace==='overview'} onOpen={openReports} onInvite={()=>navigate('invitations')} onAll={()=>navigate('clients')}/>}
          {workspace==='overview'&&<div className="agency-month-shortcuts"><button type="button" className="agency-workspace-link" onClick={()=>navigate('requests')}><AgencyIcon name="bell"/><span>Nya förfrågningar</span><strong>{inbox.length}</strong><AgencyIcon name="chevron"/></button><button type="button" className="agency-workspace-link" onClick={()=>navigate('invitations')}><AgencyIcon name="send"/><span>Skickade inbjudningar</span><strong>{outgoing.length}</strong><AgencyIcon name="chevron"/></button></div>}
          {workspace==='clients'&&selectedClient&&<section className="agency-portal-panel agency-workspace-panel"><AgencyDocuments key={selectedClient.organizationId+':'+month} customerId={selectedClient.userId} organizationId={selectedClient.organizationId} initialMonth={month}/></section>}
          {workspace==='review'&&(queueTarget?(queueTarget.kind==='report'?<section className="agency-portal-panel agency-workspace-panel"><AgencyDocuments key={queueTarget.id} customerId={queueTarget.customerId} organizationId={queueTarget.organizationId} initialMonth={queueTarget.period?.slice(0,7)??'unassigned'}/></section>:<AgencyQueueReviewSession key={queueTarget.id} initialRow={queueTarget} initialTotal={queueTotal} filters={queueFilters} onExit={()=>navigate('review')} onBusy={setReviewBusy} onChanged={queueChanged}/>):<AgencyReviewQueue filters={queueFilters} onFilters={setQueueFilters} onOpen={openQueueRow}/>)}
          {workspace==='requests'&&<section className="agency-portal-panel" aria-labelledby="inbox-heading">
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
            </section>}
          {workspace==='invitations'&&<section className="agency-portal-panel" aria-labelledby="invite-heading">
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
            </section>}
        </>}
      </main>
    </div>
    <dialog ref={dialog} className="taxora-account-dialog" aria-labelledby="agency-menu-title" onClick={event=>{if(event.target===event.currentTarget)closeMenu();}}>
      <div className="taxora-account-dialog-inner">
        <div className="taxora-account-dialog-head">
          {menuPanel!=='menu'&&<button type="button" className="taxora-header-icon" aria-label="Tillbaka" onClick={()=>setMenuPanel('menu')}><AgencyIcon name="back"/></button>}
          <h2 id="agency-menu-title">{menuHeading}</h2>
          <button type="button" className="taxora-header-icon" aria-label="Stäng" onClick={closeMenu}><AgencyIcon name="close"/></button>
        </div>
        {menuPanel==='menu'&&<>
          <div className="taxora-menu-identity"><span className="taxora-menu-avatar"><AgencyIcon name="agency"/></span><div><strong>{firm?.name||initialProfile.companyName}</strong><p>{user.email}</p><small>Redovisningsbyrå</small></div></div>
          {firm&&<nav className="agency-workspace-mobile-nav agency-workspace-nav" aria-label="Arbetsyta"><span className="agency-workspace-nav-label">ARBETSYTA</span>{navItems}</nav>}
          <nav className="taxora-menu-list" aria-label="Kontoinställningar">
            <button type="button" onClick={()=>setMenuPanel('account')}><AgencyIcon name="account"/><span>Kontouppgifter</span><AgencyIcon name="chevron"/></button>
            {firm&&<button type="button" onClick={()=>setMenuPanel('firm')}><AgencyIcon name="agency"/><span>Byråuppgifter</span><AgencyIcon name="chevron"/></button>}
            {firm&&<button type="button" onClick={()=>setMenuPanel('notice-settings')}><AgencyIcon name="bell"/><span>Notisinställningar</span><AgencyIcon name="chevron"/></button>}
            <button type="button" onClick={()=>setMenuPanel('support')}><AgencyIcon name="support"/><span>Hjälp och support</span><AgencyIcon name="chevron"/></button>
          </nav>
          <div className="taxora-menu-footer"><InstallAppButton/><button type="button" className="taxora-menu-logout" disabled={busy||reviewBusy} onClick={()=>void signOut()}><AgencyIcon name="logout"/>{busy?'Vänta …':'Logga ut'}</button>{error&&<p role="alert">{error}</p>}</div>
        </>}
        {menuPanel==='notifications'&&firm&&<><AgencyNoticeList onOpen={openNotice} onChanged={notices.refresh}/><button type="button" className="portal-minor-action" onClick={()=>setMenuPanel('notice-settings')}>Notisinställningar</button></>}
        {menuPanel==='notice-settings'&&firm&&<AgencyNoticeSettings push={push}/>}
        {menuPanel==='account'&&<AccountProfileCard email={user.email} portal="agency"/>}
        {menuPanel==='firm'&&firm&&<section className="agency-workspace-firm-details"><strong>{firm.name}</strong><p>{firm.directoryStatus==='approved'?'Godkänd för Taxoras byråkatalog':'Kataloggranskning pågår. Du kan redan bjuda in befintliga kunder.'}</p></section>}
        {menuPanel==='support'&&<div><p>Hitta svar på vanliga frågor om Taxora.</p><a href="/#support" target="_blank" rel="noopener noreferrer" className="portal-minor-action">Vanliga frågor och support</a></div>}
      </div>
    </dialog>
  </div>;
}

function AgencyIcon({ name }: { name: string }) {
  const paths: Record<string, ReactNode> = {
    overview: <><rect x="3" y="3" width="7" height="7" rx="1"/><rect x="14" y="3" width="7" height="7" rx="1"/><rect x="3" y="14" width="7" height="7" rx="1"/><rect x="14" y="14" width="7" height="7" rx="1"/></>,
    clients: <><circle cx="9" cy="8" r="3"/><path d="M3 21v-2a6 6 0 0 1 12 0v2M16 5a3 3 0 0 1 0 6m2 3a5 5 0 0 1 3 5v2"/></>,
    send: <><path d="m22 2-7 20-4-9-9-4 20-7ZM11 13 22 2"/></>,
    review: <><rect x="5" y="4" width="14" height="17" rx="2"/><path d="M9 4V2h6v2M9 12l2 2 4-4M9 18h6"/></>,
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
