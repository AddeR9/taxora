import { TaxoraIcon } from '@/shared/ui/TaxoraIcon';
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

