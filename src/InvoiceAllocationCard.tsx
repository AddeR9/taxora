import { useState } from 'react';
import type { DraftDocument } from './AccountingDocuments';
import { saveInvoiceAllocation, allocationSuggestions } from './accountingDocumentsApi';
import type { SavedAllocation } from './accountingDocumentsApi';
import { formatDocumentAmount } from './costSummary';
import { grossAllocation, invoiceLineLabel, validBusinessPercent } from './invoiceAllocationUi';

export function InvoiceAllocationCard({doc,busy}:{doc:DraftDocument;busy:boolean}) {
  const view=doc.invoiceAllocation;
  const [revision,setRevision]=useState(doc.revision??'');
  const [saved,setSaved]=useState<SavedAllocation|null>(view?.allocation??null);
  const [values,setValues]=useState<Record<number,string>>(()=>Object.fromEntries((view?.allocation?.choices??[]).map(c=>[c.index,String(c.businessPercent)])));
  const [open,setOpen]=useState(false);
  const [advanced,setAdvanced]=useState(false);
  const [pending,setPending]=useState(false);
  const [error,setError]=useState('');
  const [notice,setNotice]=useState('');
  const [suggested,setSuggested]=useState<number[]>([]);
  const [confirmed,setConfirmed]=useState(false);
  if(!view)return null;
  const summary=grossAllocation(view.lines,values);
  const money=(n:number)=>formatDocumentAmount(n,'SEK');
  function change(i:number,value:string){
    setValues(old=>({...old,[i]:value}));setSuggested(old=>old.filter(x=>x!==i));setConfirmed(false);setError('');setNotice('');
  }
  async function suggest(){
    if(pending||busy||saved)return;
    setPending(true);setError('');setNotice('');
    try{
      const result=await allocationSuggestions(doc.id);
      if(result.revision!==revision){setError('Underlaget har ändrats. Uppdatera sidan.');return;}
      const matches=result.choices.filter(c=>values[c.index]===undefined);
      setValues(old=>{const next={...old};for(const c of matches)if(next[c.index]===undefined)next[c.index]=String(c.businessPercent);return next;});
      setSuggested(matches.map(c=>c.index));setConfirmed(false);
      setNotice(matches.length?'Tidigare val har fyllts i. Kontrollera även övriga poster.':'Inga nya entydiga förslag hittades.');
    }catch{setError('Tidigare fördelningar kunde inte hämtas.');}
    finally{setPending(false);}
  }
  async function save(){
    if(!summary||!confirmed||!revision||pending||busy||!view)return;
    setPending(true);setError('');
    try{
      const result=await saveInvoiceAllocation(doc.id,revision,view.lines.map((_,index)=>({index,businessPercent:Number(values[index]??'0')})));
      setRevision(result.revision);setSaved(result.allocation);
      setValues(Object.fromEntries(result.allocation.choices.map(c=>[c.index,String(c.businessPercent)])));
      setConfirmed(false);setOpen(false);setNotice('');
    }catch{setError('Fördelningen kunde inte sparas. Uppdatera sidan och kontrollera uppgifterna.');}
    finally{setPending(false);}
  }
  return <div className="taxora-expense-preview taxora-invoice-allocation">
    <button type="button" className="taxora-doc-link taxora-allocation-toggle" aria-expanded={open} disabled={busy||pending} onClick={()=>setOpen(!open)}>{open?'Stäng fördelning':saved?'Ändra sparad fördelning':'Komplettera fakturan'}</button>
    {saved&&!open&&<small role="status">Företag: {money(saved.businessAmount)} · Ej bokfört</small>}
    {open&&<div className="taxora-expense-panel taxora-allocation-panel">
      <strong>Vilka poster tillhör företaget?</strong>
      <small>Markera företagets poster. Omarkerade poster räknas som privata när du bekräftar.</small>
      <div className="taxora-allocation-tools"><a href={'/api/accounting-documents/'+encodeURIComponent(doc.id)+'/original'} target="_blank" rel="noreferrer">Visa original</a>
        {!saved&&<button type="button" className="taxora-doc-link" disabled={busy||pending} onClick={suggest}>Använd tidigare val</button>}
      </div>
      {notice&&<small role="status">{notice}</small>}
      <fieldset disabled={busy||pending}>
        <div className="taxora-allocation-rows">
        {view.lines.map((line,i)=>{
          const value=values[i]??'0', valid=validBusinessPercent(value), selected=valid&&Number(value)>0, mixed=selected&&Number(value)<100;
          const name=invoiceLineLabel(line.description,i)+(line.subscription_suffix?' · …'+line.subscription_suffix:'');
          return <div className={'taxora-allocation-row'+(selected?' is-selected':'')} key={i}>
            <label className="taxora-allocation-choice"><input type="checkbox" checked={selected} onChange={e=>change(i,e.target.checked?'100':'0')}/>
              <span className="taxora-allocation-name">{name}{mixed&&<small>{value} % företag</small>}{suggested.includes(i)&&<small>Tidigare val</small>}</span>
              <span className="taxora-allocation-amount">{line.amount===null?'Okänt belopp':money(line.amount)}</span>
            </label>
            {advanced&&<label className="taxora-allocation-percent">Företagsandel – {name}<input type="text" inputMode="numeric" value={value} aria-invalid={!valid} onChange={e=>change(i,e.target.value)}/><span>%</span></label>}
          </div>;
        })}
        </div>
        <button type="button" className="taxora-doc-link taxora-allocation-advanced" aria-expanded={advanced} onClick={()=>setAdvanced(!advanced)}>{advanced?'Dölj procentfördelning':'Blandad användning? Ange procent'}</button>
        <dl className="taxora-allocation-totals" aria-live="polite">
          <div><dt>Företagets andel</dt><dd>{summary?money(summary.businessAmount):'–'}</dd></div>
          <div><dt>Privat andel</dt><dd>{summary?money(summary.privateAmount):'–'}</dd></div>
          <div><dt>Totalt</dt><dd>{summary?money(summary.total):'–'}</dd></div>
        </dl>
        {!summary&&<small role="alert">Kontrollera procent och belopp innan du fortsätter.</small>}
        <label className="taxora-expense-confirm"><input type="checkbox" checked={confirmed} onChange={e=>setConfirmed(e.target.checked)}/>Jag har kontrollerat att markerade poster och andelar tillhör företaget och att resten är privat.</label>
        <button type="button" className="taxora-doc-primary" disabled={!summary||!confirmed||!revision||pending||busy} onClick={save}>{pending?'Sparar …':'Bekräfta fördelning'}</button>
      </fieldset>
      <small>Belopp inklusive eventuell moms. Fördelningen är inte en kontering.</small>
      {error&&<p role="alert">{error}</p>}
    </div>}
  </div>;
}
