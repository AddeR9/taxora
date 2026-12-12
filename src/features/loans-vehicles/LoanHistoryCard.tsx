import { useEffect,useState } from 'react';
import { getLoanHistory } from '@/features/loans-vehicles/loanRegisterApi';
import type { LoanHistory,LoanNotice } from '@/features/loans-vehicles/loanRegisterApi';
import { formatDocumentAmount } from '@/features/documents/costSummary';

const money=(n:number|null)=>n==null?'–':formatDocumentAmount(n,'SEK');
const comparisons:Record<LoanNotice['comparison'],string>={
  first:'Första jämförbara avi',unknown:'Underlag räcker inte för jämförelse',
  multiple:'Flera avier samma månad – kontrollera',gap:'Månader saknas mellan avierna',
  consistent:'Beloppen stämmer mellan avierna',difference:'Skillnad mellan avierna – kontrollera'
};

export function LoanHistoryCard({loanId}:{loanId:string}){
  const [open,setOpen]=useState(false),[history,setHistory]=useState<LoanHistory|null>(null);
  const [error,setError]=useState(false),[attempt,setAttempt]=useState(0);
  useEffect(()=>{
    if(!open)return;
    let active=true;setHistory(null);setError(false);
    getLoanHistory(loanId).then(result=>{if(active)setHistory(result);}).catch(()=>{if(active)setError(true);});
    return()=>{active=false;};
  },[open,loanId,attempt]);
  const latest=history?.notices[0];
  const uniqueLatest=latest&&!history?.notices.slice(1).some(n=>n.documentDate.slice(0,7)===latest.documentDate.slice(0,7));
  return <div className="taxora-loan-history">
    <button type="button" className="taxora-doc-link" aria-expanded={open} onClick={()=>setOpen(!open)}>{open?'Dölj skuldhistorik':'Visa skuldhistorik'}</button>
    {open&&<div className="taxora-loan-history-content">
      <small>Kapitalskuld enligt avier. Varken betalning eller faktiskt skuldsaldo är verifierat.</small>
      {!history&&!error&&<small role="status">Hämtar historik …</small>}
      {error&&<div role="alert"><small>Historiken kunde inte hämtas.</small><button type="button" className="taxora-doc-link" onClick={()=>setAttempt(n=>n+1)}>Försök igen</button></div>}
      {history&&!history.notices.length&&<p>Inga bekräftade låneavier är kopplade till lånet ännu.</p>}
      {latest&&uniqueLatest&&latest.reportedBalance!=null&&<div className="taxora-loan-latest">
        <small>Senast angiven kapitalskuld · {latest.documentDate}</small>
        <strong>{money(latest.reportedBalance)}</strong>
        <small>{latest.balanceBasis==='after_payment'?'Enligt avin efter betalning':latest.balanceBasis==='before_payment'?'Enligt avin före betalning':'Tidpunkt för skulden är oklar'}</small>
      </div>}
      {history?.notices.map(n=><article className="taxora-loan-notice" key={n.documentId}>
        <strong>{n.documentDate}</strong>
        <dl><div><dt>Fakturerad amortering</dt><dd>{money(n.principal)}</dd></div>
        <div><dt>Angiven kapitalskuld</dt><dd>{money(n.reportedBalance)}</dd></div>
        <div><dt>Beräknad skuld efter betalning</dt><dd>{money(n.expectedAfter)}</dd></div></dl>
        <small className={n.comparison==='difference'||n.comparison==='multiple'||n.comparison==='gap'?'taxora-loan-warning':''}>{comparisons[n.comparison]}{n.difference!=null&&n.difference!==0?' ('+money(n.difference)+')':''}</small>
        <a href={'/api/accounting-documents/'+encodeURIComponent(n.documentId)+'/original'} download>Originalavi</a>
      </article>)}
    </div>}
  </div>;
}
