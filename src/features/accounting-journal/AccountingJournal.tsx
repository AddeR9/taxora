import {useEffect,useState} from 'react';
import {TaxoraIcon} from '@/shared/ui/TaxoraIcon';
import {portalRequest} from '@/features/customer-portal/portalRequest';
import {readAccountingJournal} from './accountingJournalApi';
import type {JournalEntry} from './accountingJournalApi';
import './accounting-journal.css';

const swedishNow=()=>new Intl.DateTimeFormat('sv-SE',{timeZone:'Europe/Stockholm',year:'numeric',month:'numeric'}).formatToParts(new Date());
const amount=(value:number,sv:boolean)=>value.toLocaleString(sv?'sv-SE':'en-GB',{minimumFractionDigits:2,maximumFractionDigits:2});
const number=(n:number)=>String(n).padStart(3,'0');

function JournalRow({entry,sv}:{entry:JournalEntry;sv:boolean}){
  const correction=entry.kind!==0;
  const kind=entry.kind===1?(sv?'Motbokning':'Reversal'):entry.kind===2?(sv?'Ersättningsverifikation':'Replacement'):
    entry.reversalId?(sv?'Rättad':'Corrected'):(sv?'Bokfört':'Registered');
  return <details className="taxora-journal-entry">
    <summary>
      <span className="taxora-journal-icon"><TaxoraIcon name={entry.kind===1?'undo':'document'} size={23}/></span>
      <span className="taxora-journal-main"><strong>{entry.kind===1?kind:entry.description}</strong>
        <small>{number(entry.registrationNumber)} · {entry.accountingDate}</small>
        <small>{correction&&entry.originalRegistrationNumber!==null?(sv?'Rättelse av ':'Correction of ')+number(entry.originalRegistrationNumber):kind}</small></span>
      <span className="taxora-journal-amount">{amount(entry.totalDebit,sv)} kr<small>{sv?'Verifikationsbelopp':'Entry amount'}</small></span>
      <span aria-hidden="true" className="taxora-journal-chevron">⌄</span>
    </summary>
    <div className="taxora-journal-details">
      {entry.correctionReason&&<p><strong>{sv?'Rättelse':'Correction'}:</strong> {entry.correctionReason}</p>}
      <div className="taxora-journal-table-scroll"><table><thead><tr><th>{sv?'Konto':'Account'}</th><th>Debet</th><th>Kredit</th></tr></thead>
      <tbody>{entry.lines.map(line=><tr key={line.lineNumber}><td>{line.account}</td><td>{line.debit?amount(line.debit,sv):'–'}</td><td>{line.credit?amount(line.credit,sv):'–'}</td></tr>)}</tbody>
      <tfoot><tr><th>{sv?'Summa':'Total'}</th><td>{amount(entry.totalDebit,sv)}</td><td>{amount(entry.totalCredit,sv)}</td></tr></tfoot></table></div>
      <small>{sv?'Registrerad':'Registered'}: {new Date(entry.registeredAt).toLocaleString(sv?'sv-SE':'en-GB',{timeZone:'Europe/Stockholm'})}</small>
      <small>{sv?'Betalningsdatum':'Payment date'}: {entry.economicDate}</small>
      <small>{sv?'Underlagsreferens':'Document reference'}: {entry.documentId}</small>
      <small>{sv?'Underlagsrevision':'Document revision'}: {entry.documentRevision}</small>
    </div>
  </details>;
}

export function AccountingJournal({sv}:{sv:boolean}){
  const [year,setYear]=useState(()=>Number(swedishNow().find(p=>p.type==='year')?.value));
  const [month,setMonth]=useState<number|null>(()=>Number(swedishNow().find(p=>p.type==='month')?.value));
  const [request,setRequest]=useState({year,month,after:0,attempt:0});
  const [entries,setEntries]=useState<JournalEntry[]>([]);
  const [next,setNext]=useState<number|null>(null);
  const [loading,setLoading]=useState(true);
  const [error,setError]=useState(false);
  const selectPeriod=(y:number,m:number|null)=>{
    setYear(y);setMonth(m);setEntries([]);setNext(null);setLoading(true);setError(false);
    setRequest(old=>({year:y,month:m,after:0,attempt:old.attempt+1}));
  };
  useEffect(()=>{
    const controller=new AbortController();
    setLoading(true);setError(false);
    void portalRequest(signal=>readAccountingJournal(request.year,request.month,request.after,signal),controller.signal)
      .then(page=>{if(controller.signal.aborted)return;setEntries(old=>request.after===0?page.entries:[...old,...page.entries.filter(e=>!old.some(o=>o.id===e.id))]);setNext(page.nextAfterRegistrationNumber);})
      .catch(()=>{if(!controller.signal.aborted)setError(true);})
      .finally(()=>{if(!controller.signal.aborted)setLoading(false);});
    return ()=>controller.abort();
  },[request]);
  const monthLabel=(m:number)=>new Intl.DateTimeFormat(sv?'sv-SE':'en-GB',{month:'long',timeZone:'UTC'}).format(new Date(Date.UTC(2026,m-1,1)));
  const currentYear=Number(swedishNow().find(p=>p.type==='year')?.value);
  return <section className="taxora-journal" aria-labelledby="taxora-journal-title">
    <span className="eyebrow">{sv?'BOKFÖRING':'ACCOUNTING'}</span>
    <h1 id="taxora-journal-title">{sv?'Bokföringsjournal':'Accounting journal'}</h1>
    <p>{sv?'Dina definitiva verifikationer, i registreringsordning.':'Your finalized entries in registration order.'}</p>
    <div className="taxora-journal-filters">
      <label>{sv?'År':'Year'}<select value={year} onChange={e=>selectPeriod(Number(e.target.value),month)}>
        {Array.from({length:Math.min(11,currentYear-1)},(_,i)=>currentYear-i).map(y=><option key={y} value={y}>{y}</option>)}
      </select></label>
      <label>{sv?'Månad':'Month'}<select value={month??''} onChange={e=>selectPeriod(year,e.target.value?Number(e.target.value):null)}>
        <option value="">{sv?'Hela året':'Whole year'}</option>{Array.from({length:12},(_,i)=>i+1).map(m=><option key={m} value={m}>{monthLabel(m)}</option>)}
      </select></label>
    </div>
    {entries.map(entry=><JournalRow key={entry.id} entry={entry} sv={sv}/>)}
    {loading&&<p role="status">{sv?'Hämtar bokföringsjournal …':'Loading journal …'}</p>}
    {error&&<div role="alert" className="portal-feedback portal-feedback-error">
      <p>{sv?'Journalen kunde inte hämtas.':'Could not load journal.'}</p>
      <button type="button" className="portal-minor-action" onClick={()=>setRequest(old=>({...old,attempt:old.attempt+1}))}>{sv?'Försök igen':'Retry'}</button>
    </div>}
    {!loading&&!error&&!entries.length&&<div className="taxora-journal-empty"><TaxoraIcon name="book" size={32}/><strong>{sv?'Inga verifikationer i perioden':'No entries in this period'}</strong><p>{sv?'Preliminära underlag visas på Hem. Bara definitiv bokföring visas här.':'Draft documents are on Home. Only finalized entries appear here.'}</p></div>}
    {!loading&&!error&&next!==null&&<button type="button" className="portal-minor-action" onClick={()=>setRequest(old=>({...old,after:next,attempt:old.attempt+1}))}>{sv?'Visa fler':'Show more'}</button>}
  </section>;
}
