import { useState } from 'react';
import type { DraftDocument } from './AccountingDocuments';
import { saveInvoiceAllocation, allocationSuggestions } from './accountingDocumentsApi';
import type { SavedAllocation } from './accountingDocumentsApi';
import { formatDocumentAmount } from './costSummary';

export function InvoiceAllocationCard({doc,busy}:{doc:DraftDocument;busy:boolean}) {
  const view = doc.invoiceAllocation;
  const [revision,setRevision] = useState(doc.revision ?? '');
  const [saved,setSaved] = useState<SavedAllocation|null>(view?.allocation ?? null);
  const [values,setValues] = useState<Record<number,string>>(()=>Object.fromEntries((view?.allocation?.choices ?? []).map(c=>[c.index,String(c.businessPercent)])));
  const [open,setOpen] = useState(false);
  const [pending,setPending] = useState(false);
  const [error,setError] = useState('');
  const [suggested,setSuggested] = useState<number[]>([]);
  const [confirmed,setConfirmed] = useState(false);
  if (!view) return null;
  const complete = view.lines.every((_,i)=>values[i] !== undefined && values[i] !== '' && /^\d{1,3}$/.test(values[i]) && Number(values[i]) <= 100);
  const money = (n:number)=>formatDocumentAmount(n,'SEK');
  function change(i:number,value:string) {
    setValues(old=>({...old,[i]:value}));setConfirmed(false);setError('');
  }
  async function suggest() {
    if (pending || busy || saved) return;
    setPending(true);setError('');
    try {
      const result = await allocationSuggestions(doc.id);
      if (result.revision !== revision) {setError('Underlaget har ändrats. Uppdatera sidan.');return;}
      setValues(old=>{const next={...old};for(const c of result.choices) if(next[c.index]===undefined || next[c.index]==='') next[c.index]=String(c.businessPercent);return next;});
      setSuggested(result.choices.map(c=>c.index));setConfirmed(false);
      if (!result.choices.length) setError('Inga entydiga tidigare fördelningar hittades.');
    } catch {setError('Tidigare fördelningar kunde inte hämtas.');}
    finally {setPending(false);}
  }
  async function save() {
    if (!complete || !confirmed || !revision || pending || busy || !view) return;
    setPending(true);setError('');
    try {
      const result = await saveInvoiceAllocation(doc.id,revision,view.lines.map((_,index)=>({index,businessPercent:Number(values[index])})));
      setRevision(result.revision);setSaved(result.allocation);setConfirmed(false);setOpen(false);
    } catch { setError('Fördelningen kunde inte sparas. Uppdatera sidan och kontrollera uppgifterna.'); }
    finally { setPending(false); }
  }
  return <div className="taxora-expense-preview">
    <button type="button" className="taxora-doc-link" aria-expanded={open} disabled={busy||pending} onClick={()=>setOpen(!open)}>
      {open?'Stäng fördelning':saved?'Ändra sparad fördelning':'Behöver kompletteras – fördela fakturan'}
    </button>
    {saved && <small role="status">Sparad fördelning: företag {money(saved.businessAmount)} · privat {money(saved.privateAmount)}. Ej bokfört.</small>}
    {open && <div className="taxora-expense-panel">
      <strong>Vilka poster tillhör företaget?</strong>
      <small>Kontrollera originalet och ange företagets andel i procent. 100 = företag, 0 = privat, däremellan blandad användning.</small>
      <a href={'/api/accounting-documents/'+encodeURIComponent(doc.id)+'/original'} target="_blank" rel="noreferrer">Öppna originalunderlag</a>
      <fieldset disabled={busy||pending}>
        {!saved && <button type="button" className="taxora-doc-link" onClick={suggest}>Föreslå från tidigare fakturor</button>}
        {suggested.length > 0 && <small>Tidigare fördelningar hittades. Kontrollera alltid förslagen innan du sparar.</small>}
        {view.lines.map((line,i)=><div key={i}>
          <label>{line.description || 'Fakturarad '+(i+1)}{line.subscription_suffix ? ' · …'+line.subscription_suffix : ''} · {line.amount == null?'Okänt belopp':money(line.amount)}
            <input type="text" inputMode="numeric" placeholder="0–100 %" value={values[i] ?? ''} onChange={e=>change(i,e.target.value)}/>
          </label>
          <div><button type="button" className="taxora-doc-link" onClick={()=>change(i,'100')}>Företag</button> · <button type="button" className="taxora-doc-link" onClick={()=>change(i,'0')}>Privat</button></div>
        </div>)}
        <label className="taxora-expense-confirm"><input type="checkbox" checked={confirmed} onChange={e=>setConfirmed(e.target.checked)}/>Jag har kontrollerat fakturaraderna och fördelningen mot originalet.</label>
        <button type="button" className="taxora-doc-primary" disabled={!complete||!confirmed||!revision||pending||busy} onClick={save}>{pending?'Sparar …':'Spara fördelning'}</button>
      </fieldset>
      <small>Fördelningen avser bruttobelopp. Moms, avbetalningar och kontering bedöms separat. Inget bokförs här.</small>
      {error && <p role="alert">{error}</p>}
    </div>}
  </div>;
}
