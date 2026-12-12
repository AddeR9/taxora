import { DocumentReviewAction } from '@/features/documents/DocumentReviewAction';
import { useState } from 'react';
import type { DraftDocument } from '@/features/documents/AccountingDocuments';
import { previewExpense } from '@/features/documents/accountingDocumentsApi';
import type { ExpensePreview } from '@/features/documents/accountingDocumentsApi';
import { formatDocumentAmount } from '@/features/documents/costSummary';

const categories: Record<string,string> = {
  '5611':'Drivmedel', '5612':'Fordonsförsäkring', '5613':'Reparation och underhåll',
  '5615':'Leasing', '5616':'Trängselskatt', '5619':'Övriga fordonskostnader',
  '6212':'Mobiltelefon', '6530':'Redovisningstjänster'
};
const payments: Record<string,string> = {'1930':'Företagets bankkonto','2018':'Betalat med privata pengar (enskild firma)','1910':'Företagets kassa','2440':'Obetald leverantörsfaktura (fakturametoden)'};
const messages: Record<string,string> = {
  unsupported_document_kind:'Dokumenttypen stöds inte.', ambiguous_document:'Underlaget är otydligt.',
  test_document:'Testunderlag kan inte användas för kontering.', missing_or_future_date:'Kontrollera datumet.',
  invalid_supplier:'Kontrollera leverantören.', unsupported_or_missing_currency:'Valutan behöver granskas.',
  invalid_gross_amount:'Kontrollera totalbeloppet.', invalid_or_missing_vat:'Kontrollera momsbeloppet.',
  vat_exceeds_gross:'Momsen överstiger totalbeloppet.'
};
const money = (n:number) => formatDocumentAmount(n,'SEK');

export function ExpensePreviewCard({doc,busy}:{doc:DraftDocument;busy:boolean}) {
  const [open,setOpen] = useState(false);
  const [category,setCategory] = useState(doc.expenseAccountHint && categories[doc.expenseAccountHint] ? doc.expenseAccountHint : '');
  const [payment,setPayment] = useState('');
  const [changeCategory,setChangeCategory] = useState(false);
  const [vat,setVat] = useState(doc.expenseGuidance?.suggestedDeductibleVat === 0 ? 'none' : '');
  const [partial,setPartial] = useState('');
  const [confirmed,setConfirmed] = useState(false);
  const [pending,setPending] = useState(false);
  const [error,setError] = useState('');
  const [result,setResult] = useState<ExpensePreview|null>(null);
  const validation = doc.expenseValidation;
  const guidance = doc.expenseGuidance;
  const specialReview = guidance?.state === 'special_review';
  if (!validation || doc.hasPosting) return null;
  const deductible = vat === 'all' ? doc.vatAmount : vat === 'none' ? 0 : vat === 'partial' && partial.trim() ? Number(partial.replace(',','.')) : null;
  const ready = !!category && !!payment && confirmed && deductible != null && Number.isFinite(deductible) && deductible >= 0 && deductible <= (doc.vatAmount ?? -1);
  function reset() { setResult(null); setError(''); setConfirmed(false); }
  async function calculate() {
    if (!ready || deductible == null || pending || busy || specialReview) return;
    setPending(true); setError(''); setResult(null);
    try {
      const response = await previewExpense(doc.id,{expenseAccount:category,paymentAccount:payment,deductibleVat:deductible,paymentConfirmed:true,vatConfirmed:true});
      if (doc.revision && response.revision !== doc.revision) { setError('Underlaget har ändrats. Uppdatera sidan innan du fortsätter.'); return; }
      if (!response.preview.hasBalancedPreview) { setError('Förslaget kunde inte beräknas. Kontrollera uppgifterna.'); return; }
      setResult(response);
    } catch { setError('Förslaget kunde inte hämtas. Uppdatera sidan och försök igen.'); }
    finally { setPending(false); }
  }
  return <div className="taxora-expense-preview">
    <DocumentReviewAction open={open} disabled={busy||pending} primary={false} onToggle={()=>setOpen(!open)} label={validation.isStructurallyValid&&!specialReview?'Komplettera uppgifter':'Kontrollera underlag'}>
      <div className="taxora-expense-panel">
      <strong>{validation.isStructurallyValid && !specialReview?'Komplettera uppgifter':'Underlaget behöver granskas'}</strong>
      <small>Ingenting bokförs eller sparas i detta steg.</small>
      <a href={'/api/accounting-documents/'+encodeURIComponent(doc.id)+'/original'} target="_blank" rel="noreferrer">Öppna originalunderlag</a>
      {!validation.isStructurallyValid ? <ul>{validation.issues.map(issue=><li key={issue}>{messages[issue] || 'En uppgift behöver kontrolleras.'}</li>)}</ul> : specialReview ? <p>Taxora kan inte ge ett säkert standardförslag för det här underlaget. Det behöver granskas särskilt innan bokföring.</p> : <>
        <dl><div><dt>Totalt</dt><dd>{money(doc.grossAmount ?? 0)}</dd></div><div><dt>Moms enligt underlaget</dt><dd>{money(doc.vatAmount ?? 0)}</dd></div></dl>
        <fieldset disabled={busy || pending}>
          {guidance?.suggestedAccount && !changeCategory ? <div><strong>Identifierad kostnad: {categories[category]}</strong> <button type="button" className="taxora-doc-link" onClick={()=>{setChangeCategory(true);reset();}}>Ändra</button></div> : <label>Vad gäller utgiften?<select value={category} onChange={e=>{setCategory(e.target.value);reset();}}><option value="">Välj kategori</option>{Object.entries(categories).map(([k,v])=><option key={k} value={k}>{v}</option>)}</select></label>}
          <label>Hur betalades utgiften?<select value={payment} onChange={e=>{setPayment(e.target.value);reset();}}><option value="">Välj betalning</option>{Object.entries(payments).map(([k,v])=><option key={k} value={k}>{v}</option>)}</select></label>
          {guidance?.suggestedDeductibleVat === 0 ? <small>Underlaget anger 0 kr moms. Inget momsavdrag föreslås.</small> : <label>Hur mycket moms får du dra av?<select value={vat} onChange={e=>{setVat(e.target.value);reset();}}><option value="">Välj momsavdrag</option><option value="all">Hela momsbeloppet</option><option value="none">Ingen moms</option><option value="partial">En del av momsen</option><option value="unknown">Vet inte – behöver hjälp</option></select></label>}
          {vat === "unknown" && <p>Avvakta med konteringen tills momsavdraget har kontrollerats.</p>}
          {vat==='partial' && <label>Avdragsgill moms (kr)<input type="text" inputMode="decimal" value={partial} onChange={e=>{setPartial(e.target.value);reset();}}/></label>}
          <small>Om du är osäker på avdragsrätt eller bokföringsmetod, avvakta med förslaget.</small>
          <label className="taxora-expense-confirm"><input type="checkbox" checked={confirmed} onChange={e=>{setConfirmed(e.target.checked);setResult(null);setError('');}}/>Jag har kontrollerat originalet, kategorin, betalningen och momsavdraget.</label>
          <button type="button" className="taxora-doc-primary" disabled={!ready || pending || busy} onClick={calculate}>{pending?'Beräknar …':'Visa konteringsförslag'}</button>
        </fieldset>
        {error && <p role="alert">{error}</p>}
        {result && <div role="status"><strong>Balanserat konteringsförslag – ej bokfört</strong><table><thead><tr><th>Konto</th><th>Debet</th><th>Kredit</th></tr></thead><tbody>{result.preview.lines.map(line=><tr key={line.account}><td>{line.account}</td><td>{line.debit?money(line.debit):'–'}</td><td>{line.credit?money(line.credit):'–'}</td></tr>)}</tbody></table><small>Förslaget är inte en verifikation och innebär inte att momsavdraget har godkänts.</small></div>}
      </>}
      </div>
    </DocumentReviewAction>
  </div>;
}
