import { useState } from 'react';
import type { DraftDocument } from './AccountingDocuments';
import { allocationSuggestions } from './accountingDocumentsApi';
import type { SavedAllocation, LineAllocation } from './accountingDocumentsApi';
import { formatDocumentAmount } from './costSummary';
import { grossAllocation, invoiceLineLabel, validBusinessPercent, applyPreviousChoices } from './invoiceAllocationUi';

export function InvoiceAllocationCard({doc,busy,onSave}:{doc:DraftDocument;busy:boolean;onSave:(id:string,revision:string,choices:LineAllocation[])=>Promise<{revision:string;allocation:SavedAllocation}>}) {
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
  const [priceChanged,setPriceChanged]=useState<number[]>([]);
  const [suggestionsLoaded,setSuggestionsLoaded]=useState(false);
  const [suggesting,setSuggesting]=useState(false);
  const [confirmed,setConfirmed]=useState(false);
  if(!view)return null;
  const summary=grossAllocation(view.lines,values);
  const unmatched=view.lines.filter((_,i)=>values[i]===undefined).length;
  const money=(n:number)=>formatDocumentAmount(n,'SEK');
  function change(i:number,value:string){
    setValues(old=>({...old,[i]:value}));setSuggested(old=>old.filter(x=>x!==i));setConfirmed(false);setError('');setNotice('');
  }
  async function suggest(){
    if(pending||suggesting||busy||saved||!view)return;
    setSuggesting(true);setError('');setNotice('');
    try{
      const result=await allocationSuggestions(doc.id);
      if(result.revision!==revision){setError('Underlaget har ändrats. Uppdatera sidan.');return;}
      const merged=applyPreviousChoices(values,result.choices,view.lines.length);
      setValues(merged.values);setSuggested(old=>[...new Set([...old,...merged.applied])]);
      setPriceChanged((result.priceChangedIndices??[]).filter(i=>Number.isInteger(i)&&i>=0&&i<view.lines.length));
      setSuggestionsLoaded(true);setConfirmed(false);
      if(merged.applied.length)setNotice('Tidigare val har fyllts i. Kontrollera att de fortfarande stämmer.');
    }catch{setError('Tidigare val kunde inte hämtas. Du kan försöka igen eller fördela själv.');}
    finally{setSuggesting(false);}
  }
  function toggle(){
    if(open){setOpen(false);return;}
    setOpen(true);
    if(!saved&&!suggestionsLoaded)void suggest();
  }
  async function save(){
    if(!summary||!confirmed||!revision||pending||suggesting||busy||!view)return;
    setPending(true);setError('');
    try{
      const result=await onSave(doc.id,revision,view.lines.map((_,index)=>({index,businessPercent:Number(values[index]??'0')})));
      setRevision(result.revision);setSaved(result.allocation);
      setValues(Object.fromEntries(result.allocation.choices.map(c=>[c.index,String(c.businessPercent)])));
      setConfirmed(false);setOpen(false);setNotice('');
    }catch{setError('Fördelningen kunde inte sparas. Uppdatera sidan och kontrollera uppgifterna.');}
    finally{setPending(false);}
  }
  return <div className="taxora-expense-preview taxora-invoice-allocation">
    <button type="button" className="taxora-doc-link taxora-allocation-toggle" aria-expanded={open} disabled={busy||pending||suggesting} onClick={toggle}>{open?'Stäng fördelning':saved?'Ändra sparad fördelning':'Komplettera fakturan'}</button>
    {saved&&!open&&<small role="status">Fördelning bekräftad · Företag: {money(saved.businessAmount)} · Privat: {money(saved.privateAmount)} · Ej bokfört</small>}
    {open&&<div className="taxora-expense-panel taxora-allocation-panel">
      <strong>Vilka poster tillhör företaget?</strong>
      <small>Markera företagets poster. Omarkerade poster räknas som privata när du bekräftar.</small>
      <div className="taxora-allocation-tools"><a href={'/api/accounting-documents/'+encodeURIComponent(doc.id)+'/original'} target="_blank" rel="noreferrer">Visa original</a>
        {!saved&&!suggestionsLoaded&&!suggesting&&error&&<button type="button" className="taxora-doc-link" disabled={busy||pending} onClick={()=>void suggest()}>Hämta tidigare val igen</button>}
      </div>
      {suggesting&&<small role="status">Hämtar tidigare val …</small>}
      {notice&&<small role="status">{notice}</small>}
      {!saved&&suggestionsLoaded&&unmatched>0&&<small className="taxora-allocation-unmatched">{unmatched} {unmatched===1?'post saknar':'poster saknar'} tidigare val. Markera de som tillhör företaget.</small>}
      <fieldset disabled={busy||pending||suggesting}>
        <div className="taxora-allocation-rows">
        {view.lines.map((line,i)=>{
          const value=values[i]??'0', valid=validBusinessPercent(value), selected=valid&&Number(value)>0, mixed=selected&&Number(value)<100;
          const name=invoiceLineLabel(line.description,i)+(line.subscription_suffix?' · …'+line.subscription_suffix:'');
          return <div className={'taxora-allocation-row'+(selected?' is-selected':'')} key={i}>
            <label className="taxora-allocation-choice"><input type="checkbox" checked={selected} onChange={e=>change(i,e.target.checked?'100':'0')}/>
              <span className="taxora-allocation-name">{name}{mixed&&<small>{value} % företag</small>}{suggested.includes(i)&&<small>Tidigare val: {selected?'företag':'privat'}</small>}{priceChanged.includes(i)&&<small className="taxora-allocation-unmatched">Ändrat belopp</small>}{!saved&&suggestionsLoaded&&values[i]===undefined&&<small>Inget tidigare val</small>}</span>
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
        <button type="button" className="taxora-doc-primary" disabled={!summary||!confirmed||!revision||pending||suggesting||busy} onClick={save}>{pending?'Sparar …':'Bekräfta fördelning'}</button>
      </fieldset>
      <small>Belopp inklusive eventuell moms. Fördelningen är inte en kontering.</small>
      {error&&<p role="alert">{error}</p>}
    </div>}
  </div>;
}
