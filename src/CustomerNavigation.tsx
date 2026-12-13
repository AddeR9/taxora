import { TaxoraIcon } from './TaxoraIcon';
import './customer-navigation.css';

export type CustomerPage = 'home' | 'accounting';

export function CustomerNavigation({page,sv,onHome,onAttach,onAccounting,onSettings}:{
  page: CustomerPage; sv: boolean; onHome:()=>void; onAttach:()=>void;
  onAccounting:()=>void; onSettings:()=>void;
}) {
  return <nav className="taxora-customer-nav" aria-label={sv?'Huvudnavigation':'Main navigation'}>
    <button type="button" aria-current={page==='home'?'page':undefined} onClick={onHome}>
      <TaxoraIcon name="home" size={24}/><span>{sv?'Hem':'Home'}</span>
    </button>
    <button type="button" className="taxora-customer-nav-attach" aria-haspopup="dialog" onClick={onAttach}>
      <span className="taxora-customer-nav-plus"><TaxoraIcon name="plus" size={22}/></span><span>{sv?'Bifoga':'Attach'}</span>
    </button>
    <button type="button" aria-current={page==='accounting'?'page':undefined} onClick={onAccounting}>
      <TaxoraIcon name="book" size={24}/><span>{sv?'Bokföring':'Accounting'}</span>
    </button>
    <button type="button" aria-haspopup="dialog" onClick={onSettings}>
      <TaxoraIcon name="settings" size={24}/><span>{sv?'Inställningar':'Settings'}</span>
    </button>
  </nav>;
}

// Navigation preview only. Never display fabricated or preliminary entries as booked.
export function CustomerAccounting({sv}:{sv:boolean}) {
  return <section className="taxora-accounting-preview" aria-labelledby="taxora-accounting-preview-title">
    <span className="eyebrow">{sv?'BOKFÖRING':'ACCOUNTING'}</span>
    <h1 id="taxora-accounting-preview-title">{sv?'Bokföring':'Accounting'}</h1>
    <p>{sv?'Här samlas din definitiva bokföring, separat från månadskontrollen.':'Your finalized bookkeeping will be available here, separately from monthly review.'}</p>
    <div className="taxora-accounting-preview-card">
      <TaxoraIcon name="book" size={28}/>
      <div><h2>{sv?'Bokföringsjournal':'Accounting journal'}</h2><p>{sv?'Inte aktiverad ännu':'Not enabled yet'}</p></div>
    </div>
    <p className="taxora-accounting-preview-note">{sv?'Journalen och rapporterna öppnas när bokföringsmotorn är ansluten. Du kan fortsätta bifoga och kontrollera underlag på Hem.':'The journal and reports will be available when the accounting engine is connected. You can continue adding and reviewing documents on Home.'}</p>
  </section>;
}
