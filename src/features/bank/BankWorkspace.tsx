import { useEffect, useRef, useState } from 'react';
import { bankApi } from '@/features/bank/bankApi';
import type {BankCostMonth,BankRow,ReviewInput,ManualDraft,LinkInput,BankInstallmentGroup,ManualBankPaymentCandidate} from '@/features/bank/bankApi';
import type { DraftDocument } from '@/features/documents/AccountingDocuments';
import {displayedCost,isConfirmedCost,isProposedCost,proposedReviews,reviewKey,searchBankRows,suggestedCostCategory,visibleCostGroups,bankLinkInput,bankMatchQueue} from '@/features/bank/bankCostView';
import '@/features/bank/bankWorkspace.css';
import { BankSourceIcon, BankMatchIcon } from '@/shared/ui/BankSourceIcon';
import { CostCategoryIcon, TaxoraIcon } from '@/shared/ui/TaxoraIcon';

const categories:Record<string,string>={fuel:'Drivmedel',petrol:'Bensin',diesel:'Diesel',charging:'Elbilsladdning',car_wash:'Biltvätt',tyres:'Däck och däckbyte',service:'Service och reparation',parking:'Parkering',inspection:'Besiktning',vehicle_tax_or_fee:'Fordonsskatt / avgift',insurance:'Försäkring',financing:'Finansiering',telephony:'Telefoni',reporting_centre:'Redovisningscentral',other:'Övrigt'};
const money=(n:number)=>n.toLocaleString('sv-SE',{style:'currency',currency:'SEK'});
const monthLabel=(month:string)=>new Intl.DateTimeFormat('sv-SE',{month:'long',year:'numeric',timeZone:'UTC'}).format(new Date(month+'-01T00:00:00Z'));
const message=(e:unknown)=>e instanceof Error?e.message:'Något gick fel. Försök igen.';
const localDate=()=>new Date().toLocaleDateString('sv-SE');
function Category({value,onChange}:{value:string;onChange:(s:string)=>void}){
  return <select required value={value} onChange={e=>onChange(e.target.value)}><option value="">Välj kategori</option>{Object.entries(categories).map(([v,t])=><option key={v} value={v}>{t}</option>)}</select>;
}
function ExpenseRow({row,category,busy,onSave,onCategory,onRemove,onLink,onRelease,exception=false}:{row:BankRow;category:string;busy:boolean;onSave:(r:ReviewInput)=>void;onCategory:(category:string)=>void;onRemove:()=>void;onLink:(row:BankRow)=>void;onRelease:(id:string)=>void;exception?:boolean}){
  const [menu,setMenu]=useState(false);
  const [edit,setEdit]=useState<'category'|'split'|'add'|null>(null);
  const [cat,setCat]=useState(category||'other');
  const [partial,setPartial]=useState(String(row.review.businessAmount??''));
  const start=(mode:'category'|'split'|'add')=>{setMenu(false);setCat(category||'other');setEdit(mode);};
  const save=()=>{
    if(edit==='category'&&isProposedCost(row)){onCategory(cat);setEdit(null);return;}
    const amount=edit==='split'?Number(partial.replace(',','.')):isConfirmedCost(row)&&row.review.decision==='mixed'?row.review.businessAmount!:-row.amount;
    onSave({transactionId:row.id,version:row.review.version,decision:amount===-row.amount?'business':'mixed',category:cat,businessAmount:amount});setEdit(null);
  };
  return <div className="taxora-expense-row">
    <div className="taxora-bank-rowhead"><CostCategoryIcon category={exception ? null : category}/><div><strong>{row.description}</strong><small><BankSourceIcon bank={row.bankSource} size={20}/> {row.bookingDate}{isConfirmedCost(row)?' · Bekräftad':exception?' · Ej med i kostnaderna':''}</small></div>
      <strong>{money(exception?-row.amount:displayedCost(row))}</strong>
      {exception?<button type="button" className="taxora-bank-secondary" disabled={busy} onClick={()=>start('add')}>Lägg till</button>:
        <button type="button" className="taxora-expense-more" aria-label={'Åtgärder för '+row.description} aria-expanded={menu} disabled={busy} onClick={()=>setMenu(!menu)}><TaxoraIcon name="more"/></button>}
    </div>
    {!exception&&row.documentMatch?.state==='suggested'&&row.documentMatch.documentId&&<div className="taxora-bank-match"><BankMatchIcon bank={row.bankSource} state="suggested"/><small>{row.documentMatch.paymentId?'Registrerat betalningsdatum '+(row.documentMatch.confirmedPaymentDate??'')+' · Bankdatum '+row.bookingDate:row.documentMatch.matchBasis==='placement_month'?'Möjlig matchning via vald månad – kontrollera originalet':row.documentMatch.matchBasis==='due_date'?'Möjlig fakturamatchning (även sen betalning) – kontrollera originalet':'Möjligt matchande underlag'}</small>{bankLinkInput(row)&&<button type="button" className="taxora-bank-secondary" disabled={busy} onClick={()=>onLink(row)}>{row.documentMatch.paymentId?'Koppla till betalning':'Koppla underlag'}</button>}<a href={'/api/accounting-documents/'+encodeURIComponent(row.documentMatch.documentId)+'/original'} download>Visa original</a></div>}
    {row.documentMatch?.state==='linked'&&<div className="taxora-bank-match"><BankMatchIcon bank={row.bankSource} state="linked"/><a href={'/api/accounting-documents/'+encodeURIComponent(row.documentMatch.documentId!)+'/original'} download>Visa original</a><button type="button" className="taxora-bank-secondary" disabled={busy} onClick={()=>onRelease(row.documentMatch!.linkId!)}>Ta bort koppling</button></div>}
    {row.documentMatch?.state==='stale'&&<div className="taxora-bank-match"><BankMatchIcon bank={row.bankSource} state="stale"/><small>Underlaget eller kostnaden har ändrats.</small><button type="button" className="taxora-bank-secondary" disabled={busy} onClick={()=>onRelease(row.documentMatch!.linkId!)}>Ta bort gammal koppling</button></div>}
    {!exception&&row.documentMatch?.state==='reserved'&&<small>Underlaget är kopplat till en annan betalning.</small>}
    {!exception&&row.documentMatch?.state==='ambiguous'&&<small>Flera möjliga matchningar – inte kopplat.</small>}
    {menu&&row.documentMatch?.state==='linked'&&row.documentMatch.paymentId&&<div className="taxora-expense-menu">
      <small>Ta bort bankkopplingen innan du ändrar bankkostnaden. Den registrerade betalningen finns kvar.</small>
      <button type="button" disabled={busy} onClick={()=>{setMenu(false);onRelease(row.documentMatch!.linkId!);}}><TaxoraIcon name="remove" size={18}/> Ta bort koppling</button>
    </div>}
    {menu&&!(row.documentMatch?.state==='linked'&&row.documentMatch.paymentId)&&<div className="taxora-expense-menu">
      <button type="button" disabled={busy} onClick={()=>start('category')}><TaxoraIcon name="edit" size={18}/> Ändra kategori</button>
      <button type="button" disabled={busy} onClick={()=>start('split')}><TaxoraIcon name="split" size={18}/> Dela upp kostnad</button>
      <button type="button" className="taxora-expense-remove" disabled={busy} onClick={()=>{setMenu(false);onRemove();}}><TaxoraIcon name="remove" size={18}/> Ta bort kostnad</button>
    </div>}
    {edit&&<form className="taxora-expense-edit" onSubmit={e=>{e.preventDefault();save();}}>
      <label>Kategori<Category value={cat} onChange={setCat}/></label>
      {edit==='split'&&<label>Företagets del (kr)<input inputMode="decimal" value={partial} onChange={e=>setPartial(e.target.value)} required/></label>}
      <div className="taxora-bank-choices"><button className={'taxora-doc-primary'+(edit==='category'&&isProposedCost(row)?'':' taxora-doc-confirm')} disabled={busy||!cat||(edit==='split'&&!(Number(partial.replace(',','.'))>0&&Number(partial.replace(',','.'))< -row.amount))}>{edit==='category'&&isProposedCost(row)?'Spara kategori':'Bekräfta kostnad'}</button><button type="button" className="taxora-bank-secondary" onClick={()=>setEdit(null)}>Avbryt</button></div>
    </form>}
  </div>;
}
function CostGroup({title,rows,total,category,busy,onSave,onCategory,onRemove,onLink,onRelease}:{title:string;rows:BankRow[];total:number;category:string;busy:boolean;onSave:(r:ReviewInput)=>void;onCategory:(row:BankRow,category:string)=>void;onRemove:(row:BankRow)=>void;onLink:(row:BankRow)=>void;onRelease:(id:string)=>void}){
  const [open,setOpen]=useState(false);const [limit,setLimit]=useState(25);
  return <section className="taxora-bank-group"><button type="button" className="taxora-bank-group-toggle" aria-expanded={open} onClick={()=>setOpen(!open)}>
    <span className="taxora-cost-group-label"><CostCategoryIcon category={category}/><span><strong>{title}</strong><small>{rows.length} köp</small></span></span><strong>{money(total)}</strong><span aria-hidden="true">{open?'−':'+'}</span>
    </button>{open&&<div className="taxora-expense-list">{rows.slice(0,limit).map(r=><ExpenseRow key={reviewKey(r)} row={r} category={category} busy={busy} onSave={onSave} onCategory={c=>onCategory(r,c)} onRemove={()=>onRemove(r)} onLink={onLink} onRelease={onRelease}/>)}
    {rows.length>limit&&<button type="button" className="taxora-bank-secondary" onClick={()=>setLimit(n=>n+25)}>Visa fler ({rows.length-limit} kvar)</button>}</div>}</section>;
}
export function BankWorkspace({documents,months,refreshVersion,onChanged}:{documents:DraftDocument[];months:BankCostMonth[];refreshVersion:number;onChanged:()=>void}){
  const [month,setMonth]=useState('');
  const [rows,setRows]=useState<BankRow[]>([]);
  const [loadedMonth,setLoadedMonth]=useState('');
  const [loading,setLoading]=useState(false);
  const [paymentPilot,setPaymentPilot]=useState(false);
  const [manualGroups,setManualGroups]=useState<BankInstallmentGroup[]|null>(null);
  const [manualInvoice,setManualInvoice]=useState('');
  const [manualRows,setManualRows]=useState<string[]>([]);
  const [manualBankId,setManualBankId]=useState('');
  const [manualCandidates,setManualCandidates]=useState<ManualBankPaymentCandidate[]|null>(null);
  const [installments,setInstallments]=useState<BankInstallmentGroup[]>([]);
  const [installmentDates,setInstallmentDates]=useState<Record<string,string>>({});
  const [analysis,setAnalysis]=useState('');
  const [overrides,setOverrides]=useState<Record<string,string>>({});
  const [undo,setUndo]=useState<{row:BankRow;month:string}|null>(null);
  const [query,setQuery]=useState('');
  const [manualOpen,setManualOpen]=useState(false);
  const [drafts,setDrafts]=useState<ManualDraft[]>([]);
  const [busy,setBusy]=useState(false);
  const lock=useRef(false);
  const [error,setError]=useState('');
  const [notice,setNotice]=useState('');
  const [draftId,setDraftId]=useState(()=>crypto.randomUUID());
  const [date,setDate]=useState(localDate);
  const [merchant,setMerchant]=useState('');
  const [amount,setAmount]=useState('');
  const [category,setCategory]=useState('');
  const [payment,setPayment]=useState('private');
  const [documentId,setDocumentId]=useState('');
  const [note,setNote]=useState('');
  const current=months.some(m=>m.month===month)?month:months[0]?.month||'';
  useEffect(()=>{
    let active=true;setLoadedMonth('');setRows([]);setManualBankId('');setManualCandidates(null);setPaymentPilot(false);setManualGroups(null);setManualInvoice('');setManualRows([]);setInstallments([]);setInstallmentDates({});setLoading(!!current);
    if(!current)return;
    bankApi.installments(current).then(result=>{if(active){setInstallments(result.groups);setPaymentPilot(result.available);}}).catch(()=>{if(active)setInstallments([]);});
    bankApi.monthCosts(current).then(result=>{if(active){setRows(result);setLoadedMonth(current);}}).catch(e=>{if(active)setError(message(e));}).finally(()=>{if(active)setLoading(false);});
    return ()=>{active=false;};
  },[current,refreshVersion,documents]);
  useEffect(()=>{
    let active=true;let previous='';setAnalysis('');
    if(!current)return;
    const poll=async()=>{
      try{
        const {state}=await bankApi.analysisStatus(current);
        if(!active)return;
        setAnalysis(state);
        if(previous==='processing'&&state!=='processing'&&!lock.current){
          const updated=await bankApi.monthCosts(current);
          if(active&&!lock.current)setRows(updated);
        }
        previous=state;
      }catch{if(active)setAnalysis('unavailable');}
    };
    void poll();const timer=window.setInterval(()=>void poll(),8000);
    return()=>{active=false;window.clearInterval(timer);};
  },[current,refreshVersion]);
  const run=async(fn:()=>Promise<void>)=>{if(lock.current)return;lock.current=true;setBusy(true);setError('');setNotice('');try{await fn();}catch(e){setError(message(e));}finally{lock.current=false;setBusy(false);}};
  const saveReview=(input:ReviewInput[],success:string,removed?:BankRow)=>void run(async()=>{
    await bankApi.reviewMonth(current,input);
    setRows(old=>old.map(r=>{const change=input.find(c=>c.transactionId===r.id);return change?{...r,review:{version:change.version+1,decision:change.decision,category:change.category,businessAmount:change.businessAmount}}:r;}));
    setUndo(removed?{row:removed,month:current}:null);setNotice(success);onChanged();
  });
  const remove=(r:BankRow)=>saveReview([{transactionId:r.id,version:r.review.version,decision:'private',category:null,businessAmount:0}],'Kostnaden har tagits bort.',r);
  const confirmLinks=(rows:BankRow[])=>void run(async()=>{
    const links=rows.map(bankLinkInput).filter((l):l is LinkInput=>l!==null);
    if(!links.length)return;
    const supplemental=links.filter(l=>l.paymentId);
    if(supplemental.length&&links.length!==1)throw new Error('Bekräfta kopplingen till en registrerad betalning separat.');
    const result=supplemental.length?await bankApi.attachPayment(supplemental[0]):await bankApi.confirmLinks(current,links);
    // Do not keep actionable suggestions on screen after a successful write.
    setRows(old=>old.filter(r=>!links.some(l=>l.transactionId===r.id)));
    setLoadedMonth('');
    setNotice(result.count===1?'Underlaget har kopplats.':result.count+' underlag har kopplats.');
    onChanged();
  });
  const confirmInstallments=(group:BankInstallmentGroup,explicit=false)=>void run(async()=>{
    await bankApi.confirmInstallments(group,installmentDates,explicit);setInstallments([]);setManualGroups(null);setManualRows([]);setLoadedMonth('');
    setNotice('Delbetalningarna har registrerats och kopplats.');onChanged();
  });
  const searchManualPayment=()=>void run(async()=>{
    const row=rows.find(r=>r.id===manualBankId);if(!row)return;
    setManualCandidates(await bankApi.manualPaymentCandidates(row));
  });
  const attachManualPayment=(candidate:ManualBankPaymentCandidate)=>void run(async()=>{
    const row=rows.find(r=>r.id===manualBankId);if(!row)return;
    await bankApi.attachPayment({transactionId:row.id,reviewVersion:row.review.version,
      documentId:candidate.documentId,documentRevision:candidate.documentRevision,paymentId:candidate.paymentId,
      confirmedPaymentDate:candidate.paymentDate,explicitSelection:true});
    setManualCandidates(null);setManualBankId('');setLoadedMonth('');
    setNotice('Bankunderlaget har kopplats till betalningen.');onChanged();
  });
  const releaseLink=(id:string)=>void run(async()=>{await bankApi.releaseLink(id);setNotice('Kopplingen har tagits bort.');onChanged();});
  const chosenInvoice=manualGroups?.find(g=>g.documentId===manualInvoice);
  const chosenRows=chosenInvoice?.rows.filter(r=>manualRows.includes(r.transactionId))??[];
  const chosenTotal=chosenRows.reduce((n,r)=>n+Math.round(r.amount*100),0)/100;
  const activeRows=loadedMonth===current?rows:[];
  const matchQueue=bankMatchQueue(activeRows);
  const [matchLimit,setMatchLimit]=useState(10);
  useEffect(()=>setMatchLimit(10),[current]);
  const groups=visibleCostGroups(activeRows,overrides);
  const proposals=proposedReviews(activeRows,overrides);
  const proposedAmount=proposals.reduce((n,r)=>n+Math.round(r.businessAmount*100),0)/100;
  const confirmed=activeRows.filter(isConfirmedCost);
  const confirmedAmount=confirmed.reduce((n,r)=>n+Math.round(displayedCost(r)*100),0)/100;
  const disabled=busy||loading||loadedMonth!==current;
  const exceptions=query.trim().length>=2?searchBankRows(activeRows.filter(r=>!isConfirmedCost(r)&&!isProposedCost(r)),query).slice(0,25):[];
  return <section className="taxora-doc-upload taxora-bank-workspace" aria-labelledby="taxora-bank-title">
    <span className="portal-step">STEG 2</span><h2 id="taxora-bank-title">Dina företagskostnader</h2>
    <p>Kontrollera förslagen. Ändra eller ta bort vid behov.</p>
    {error&&<p role="alert" className="taxora-bank-error">{error}</p>}{notice&&<p role="status">{notice}</p>}
    {undo&&undo.month===current&&<button type="button" className="taxora-bank-secondary" disabled={disabled} onClick={()=>saveReview([{transactionId:undo.row.id,version:undo.row.review.version+1,decision:undo.row.review.decision,category:undo.row.review.category,businessAmount:undo.row.review.businessAmount}],'Kostnaden har återställts.')}><TaxoraIcon name="undo" size={18}/> Ångra borttagning</button>}
    {months.length>0?<><label>Månad<select value={current} disabled={busy} onChange={e=>{setMonth(e.target.value);setQuery('');setUndo(null);setError('');setNotice('');}}>{months.map(m=><option key={m.month} value={m.month}>{monthLabel(m.month)}</option>)}</select></label>
      {analysis==='processing'&&<p role="status">Taxora analyserar kontoutdraget. Fler kostnadsförslag kan tillkomma.</p>}
      {analysis==='failed'&&<p role="status">Analysen kunde inte slutföras. Du kan fortfarande kontrollera betalningarna.</p>}
      {analysis==='not_started'&&<p role="status">Kontoutdraget har ännu inte analyserats automatiskt.</p>}
      {analysis==='done'&&<small>Automatisk analys avslutad. Kontrollera kostnadsförslagen.</small>}
      {loading?<p role="status">Läser kostnader …</p>:loadedMonth===current&&<>
        <div className="taxora-bank-overview"><small>Föreslagna företagskostnader</small><strong className="taxora-bank-total">{money(proposedAmount)}</strong><small>{proposals.length} köp att bekräfta</small>{confirmed.length>0&&<small>Bekräftat från banken: {money(confirmedAmount)}</small>}</div>
        {paymentPilot&&<details className="taxora-match-queue"><summary>Välj registrerad betalning manuellt</summary>
          <small>För flera möjliga matchningar eller större datumskillnad. Samma belopp och leverantör krävs.</small>
          <label>Bankrad<select value={manualBankId} disabled={disabled} onChange={e=>{setManualBankId(e.target.value);setManualCandidates(null);}}>
            <option value="">Välj bankrad</option>{confirmed.filter(r=>r.review.decision==='business'&&r.review.businessAmount===-r.amount&&!['linked','stale'].includes(r.documentMatch?.state??'')).map(r=><option key={r.id} value={r.id}>{r.bookingDate} · {r.description} · {money(-r.amount)}</option>)}
          </select></label>
          <button type="button" className="taxora-bank-secondary" disabled={disabled||!manualBankId} onClick={searchManualPayment}>Hitta betalningar</button>
          {manualCandidates?.length===0&&<small>Inga valbara registrerade betalningar.</small>}
          {manualCandidates?.map(c=><div key={c.paymentId} className="taxora-match-candidate"><strong>{c.supplier} · {money(c.amount)}</strong><small>Registrerat betalningsdatum {c.paymentDate}</small><a href={'/api/accounting-documents/'+encodeURIComponent(c.documentId)+'/original'} download>Visa original</a><button type="button" className="taxora-doc-primary taxora-doc-confirm" disabled={disabled} onClick={()=>attachManualPayment(c)}>Bekräfta samma betalning</button></div>)}
        </details>}
        {paymentPilot&&<details className="taxora-match-queue"><summary>Välj delbetalningar manuellt</summary>
          <small>Välj fakturan och exakt de bankrader som hör till den. Summan måste täcka hela fakturan.</small>
          <button type="button" className="taxora-bank-secondary" disabled={disabled} onClick={()=>void run(async()=>{setManualGroups((await bankApi.installments(current,true)).groups);setManualInvoice('');setManualRows([]);})}>Hitta valbara fakturor</button>
          {manualGroups?.length===0&&<small>Inga valbara fakturor.</small>}
          {!!manualGroups?.length&&<label>Faktura<select value={manualInvoice} disabled={disabled} onChange={e=>{setManualInvoice(e.target.value);setManualRows([]);}}><option value="">Välj faktura</option>{manualGroups.map(g=><option key={g.documentId} value={g.documentId}>{g.supplier} · {g.documentDate} · {money(g.invoiceAmount??0)}</option>)}</select></label>}
          {chosenInvoice&&<><a href={'/api/accounting-documents/'+encodeURIComponent(chosenInvoice.documentId)+'/original'} download>Visa original</a>
            {chosenInvoice.rows.map(r=><div key={r.transactionId}><label><input type="checkbox" checked={manualRows.includes(r.transactionId)} disabled={disabled} onChange={e=>setManualRows(old=>e.target.checked?[...old,r.transactionId]:old.filter(id=>id!==r.transactionId))}/>{r.bookingDate} · {money(r.amount)}</label>
              {manualRows.includes(r.transactionId)&&<label>Faktiskt betalningsdatum<input type="date" min={chosenInvoice.documentDate} max={chosenInvoice.latestPaymentDate} value={installmentDates[r.transactionId]??r.bookingDate} disabled={disabled} onChange={e=>setInstallmentDates(old=>({...old,[r.transactionId]:e.target.value}))}/></label>}</div>)}
            <strong>{money(chosenTotal)} av {money(chosenInvoice.invoiceAmount??0)}</strong>
            <button type="button" className="taxora-doc-primary taxora-doc-confirm" disabled={disabled||chosenRows.length<2||chosenRows.length>20||chosenTotal!==chosenInvoice.invoiceAmount||chosenRows.some(r=>{const d=installmentDates[r.transactionId]??r.bookingDate;return !d||d<chosenInvoice.documentDate||d>chosenInvoice.latestPaymentDate;})} onClick={()=>confirmInstallments({...chosenInvoice,rows:chosenRows},true)}>Bekräfta valda delbetalningar</button>
          </>}
        </details>}
        {installments.length>0&&<section className="taxora-match-queue" aria-label="Matchande delbetalningar">
          <h3>Matchande delbetalningar</h3>
          {installments.map(group=><div key={group.documentId} className="taxora-match-candidate">
            <div className="taxora-bank-rowhead"><strong>{group.supplier}</strong><strong>{money(group.rows.reduce((sum,r)=>sum+Math.round(r.amount*100),0)/100)}</strong></div>
            {group.rows.map(r=><div key={r.transactionId}><small>Bankdatum {r.bookingDate} · {money(r.amount)}</small><label>Betalningsdatum<input type="date" min={group.documentDate} max={group.latestPaymentDate} value={installmentDates[r.transactionId]??r.bookingDate} disabled={disabled} onChange={e=>setInstallmentDates(old=>({...old,[r.transactionId]:e.target.value}))}/></label></div>)}
            <small>Kontrollera att alla rader avser fakturan. Du kan ändra faktiskt betalningsdatum (högst 30 dagar från bankdatumet).</small>
            <div className="taxora-bank-choices"><a href={'/api/accounting-documents/'+encodeURIComponent(group.documentId)+'/original'} download>Visa original</a><button type="button" className="taxora-doc-primary taxora-doc-confirm" disabled={disabled||group.rows.some(r=>{const d=installmentDates[r.transactionId]??r.bookingDate;return !d||d<group.documentDate||d>group.latestPaymentDate||Math.abs(Date.parse(d)-Date.parse(r.bookingDate))>30*86400000;})} onClick={()=>confirmInstallments(group)}>Bekräfta {group.rows.length} delbetalningar</button></div>
          </div>)}
        </section>}
        {(matchQueue.ready.length>0||matchQueue.pending.length>0)&&<section className="taxora-match-queue" aria-label="Matchande underlag">
          <h3>Matchande underlag <span>({matchQueue.ready.length+matchQueue.pending.length})</span></h3>
          <p>Taxora har hittat möjliga kopplingar mellan betalningar och dina uppladdade underlag.</p>
          {matchQueue.pending.length>0&&<small>{matchQueue.pending.length} förslag kan kopplas när du har bekräftat företagskostnaderna nedan.</small>}
          {matchQueue.ready.slice(0,matchLimit).map(r=>{
            const match=r.documentMatch!;
            const doc=documents.find(d=>d.id===match.documentId&&d.revision===match.documentRevision);
            const due=doc?.portalAssessment?.revision===doc?.revision?doc?.portalAssessment?.dates.dueDate:null;
            return <div key={r.id} className="taxora-match-candidate">
              <div className="taxora-bank-rowhead"><div><strong>{doc?.supplier||doc?.fileName||r.description}</strong><small><BankSourceIcon bank={r.bankSource} size={20}/> Bankbetalning {r.bookingDate}{due?' · Förfallodatum '+due:''}</small></div><strong>{money(-r.amount)}</strong></div>
              {doc&&<small>{doc.kind==='invoice'?'Faktura':'Kvitto'}{doc.documentDate?' · '+doc.documentDate:''}{doc.grossAmount!=null?' · '+money(doc.grossAmount):''}</small>}
              {match.matchBasis==='placement_month'&&<small>Samma leverantör och belopp i vald månad. Fakturadatum eller förfallodatum saknas eller är osäkert. Kontrollera originalet.</small>}
              {match.matchBasis==='due_date'&&<small>Fakturadatum och betalningsdatum kan skilja sig. Kontrollera att betalningen avser just detta underlag.</small>}
              {match.matchBasis==='payment_date'&&<small>Matchar föreslaget betalningsdatum. Kontrollera originalet.</small>}
              {match.matchBasis==='manual_payment'&&<small>Betalningen är redan registrerad ({match.confirmedPaymentDate}). Bekräfta att bankraden avser samma betalning. Betalningsdatumet ändras inte.</small>}
              <div className="taxora-bank-choices"><a className="taxora-match-original" href={'/api/accounting-documents/'+encodeURIComponent(match.documentId!)+'/original'} download>Visa original</a><button type="button" className="taxora-doc-primary taxora-doc-confirm" disabled={disabled} onClick={()=>confirmLinks([r])}>Bekräfta koppling</button></div>
            </div>;
          })}
          {matchQueue.ready.length>matchLimit&&<button type="button" className="taxora-bank-secondary" onClick={()=>setMatchLimit(n=>n+10)}>Visa fler matchningar ({matchQueue.ready.length-matchLimit})</button>}
          {matchQueue.bulk.length>1&&<button type="button" className="taxora-doc-primary taxora-doc-confirm" disabled={disabled} onClick={()=>confirmLinks(matchQueue.bulk)}>Bekräfta {matchQueue.bulk.length} matchningar med direkt datummatch</button>}
        </section>}
        {groups.length===0&&<p>Inga föreslagna eller bekräftade kostnader för månaden.</p>}
        {groups.map(g=><CostGroup key={current+':'+g.key} title={categories[g.key]||g.key} rows={g.rows} total={g.total} category={g.key} busy={disabled} onSave={r=>saveReview([r],'Kostnaden har sparats.')} onCategory={(r,c)=>setOverrides(old=>({...old,[reviewKey(r)]:c}))} onRemove={remove} onLink={r=>confirmLinks([r])} onRelease={releaseLink}/>)}
        {proposals.length>0&&<button type="button" className="taxora-doc-primary taxora-doc-confirm" disabled={disabled} onClick={()=>saveReview(proposals,'Kostnaderna har bekräftats.')}>Bekräfta samtliga kostnader ({proposals.length})</button>}
        <small>Bekräftade bankbetalningar visas direkt i månadsöversikten. Taxora söker efter matchande kvitton och fakturor. Bekräfta matchande underlag för att skilja kopplade betalningar från betalningar som ännu inte är avstämda. Drivmedel behöver rätt bränsletyp och underlag för moms.</small>
      </>}
    </>:<p>Bifoga ett kontoutdrag ovan så hittar Taxora möjliga företagskostnader.</p>}
    <button type="button" className="taxora-bank-secondary taxora-bank-action" disabled={busy} aria-expanded={manualOpen} onClick={()=>{setManualOpen(!manualOpen);if(!manualOpen)void run(async()=>setDrafts(await bankApi.drafts()));}}>＋ Lägg till kostnad <span aria-hidden="true">{manualOpen?'−':'+'}</span></button>
    {manualOpen&&<div className="taxora-expense-manual">
      {current&&loadedMonth===current&&<><h3>Hitta en betalning i kontoutdraget</h3><p>Sök efter ett köp som saknas bland förslagen. Då behöver du inte skapa en ny kostnad.</p><label>Sök betalning<input type="search" value={query} onChange={e=>setQuery(e.target.value)} placeholder="Handlare eller datum"/></label>
        {query.trim().length>=2&&exceptions.length===0&&<p>Inga andra betalningar matchar.</p>}
        {exceptions.map(r=><ExpenseRow key={reviewKey(r)} row={r} category={r.review.category||suggestedCostCategory(r)||'other'} busy={disabled} exception onSave={v=>saveReview([v],'Kostnaden har lagts till.')} onCategory={()=>{}} onRemove={()=>{}} onLink={r=>confirmLinks([r])} onRelease={releaseLink}/>)}
        <small>Visar högst 25 sökträffar i den valda månaden. För billån: kontrollera amortering och ränta mot fakturan, inte hela bankbetalningen.</small></>}
      <h3>Registrera kostnad manuellt</h3>
          <form onSubmit={e=>{e.preventDefault();void run(async()=>{await bankApi.manual({id:draftId,expenseDate:date,merchant,amount:Number(amount.replace(',','.')),category,payment,documentId:documentId||null,note:note||null});setNotice('Kostnadsutkast sparat.');setDraftId(crypto.randomUUID());setMerchant('');setAmount('');setCategory('');setNote('');setDocumentId('');setDrafts(await bankApi.drafts());});}}>
            <label>Datum<input type="date" required max={localDate()} value={date} onChange={e=>setDate(e.target.value)}/></label>
            <label>Handlare<input required maxLength={160} value={merchant} onChange={e=>setMerchant(e.target.value)}/></label>
            <label>Belopp (inkl. moms)<input inputMode="decimal" required value={amount} onChange={e=>setAmount(e.target.value)}/></label>
            <label>Kategori<Category value={category} onChange={setCategory}/></label>
            <label>Betalat med<select value={payment} onChange={e=>setPayment(e.target.value)}><option value="business">Företagskonto</option><option value="private">Privat konto</option><option value="cash">Kontant</option></select></label>
            <label>Befintligt underlag (valfritt)<select value={documentId} onChange={e=>setDocumentId(e.target.value)}><option value="">Inget valt</option>{documents.filter(d=>(d.kind==='receipt'||d.kind==='invoice')&&!d.incomeStatementJson&&d.analysisState!=='income_review'&&d.analysisState!=='manual_akarnet').map(d=><option key={d.id} value={d.id}>{d.supplier||d.fileName} · {d.documentDate||d.month}</option>)}</select></label>
            <small>Nya kvitton kan bifogas via uppladdningsytan överst. Finns betalningen i ett importerat kontoutdrag? Bekräfta bankraden där i stället för att lägga till ett nytt utkast.</small>
            <label>Anteckning (valfritt)<input maxLength={500} value={note} onChange={e=>setNote(e.target.value)}/></label>
            <button className="taxora-doc-primary" disabled={busy||!category||!(Number(amount.replace(',','.'))>0)}>Spara kostnadsutkast</button>
          </form>
          <h3>Sparade kostnadsutkast</h3>{drafts.length===0&&<p>Inga utkast ännu.</p>}{drafts.map(d=><div key={d.id} className="taxora-bank-rowhead"><div><strong>{d.merchant}</strong><small>{d.expenseDate} · Ej bokfört</small></div><strong>{money(d.amount)}</strong></div>)}

    </div>}
  </section>;
}
