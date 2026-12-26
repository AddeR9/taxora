import { pushApi } from '@/features/push/pushApi';
import { useEffect, useRef, useState } from 'react';
import { kindLabels, monthLabel } from '@/features/documents/AccountingDocuments';
import type { DocumentKind } from '@/features/documents/AccountingDocuments';
import type { ReportDetails } from '@/features/connections/connectionApi';
import { reportStatus } from '@/features/customer-portal/MonthlyReports';
import { AgencyOriginalPreview } from '@/features/agency-portal/AgencyOriginalPreview';
import type {PortalDocumentAssessment} from '@/features/documents/documentAssessmentView';
import {categoryNames,currentPortalAssessment,portalAssessmentLabels} from '@/features/documents/documentAssessmentView';
import { ManualPostingForm, type PostingCategory } from '@/features/documents/ManualPostingForm';
import { PaymentConfirmationCard, type BookingView } from '@/features/documents/PaymentConfirmationCard';

type Placement = { id: string; state: 'proposed' | 'needs_payment_answer'; label: string; category: string; deductibleVat: number; paymentEvidence?: string | null; checkedByTaxora: boolean };
type Doc = { id: string; fileName: string; kind: DocumentKind; period: string | null; documentDate: string | null; supplier: string | null; grossAmount: number | null; vatAmount: number | null; currency: string | null; status: string; analysisState: string; revision: string; portalAssessment?: PortalDocumentAssessment | null; reviewedAt: string | null; postingJson: string | null; postingHintsJson: string | null; postingHintState: string | null; postingHintStartedAt: string | null; placement?: Placement | null; booking?: BookingView | null };
const placementPayments=(evidence?:string|null):[string,string][]=>evidence==='cash'?[['business','Företagets kassa (1910)'],['private','Privat (2018)']]:[['business','Företagets konto (1930)'],['private','Privat (2018)']];
type Review = { kind: DocumentKind; supplier: string; documentDate: string; month: string; currency: string; grossAmount: string; vatAmount: string };
type Hint = {category:string; expenseAccount:string|null; evidence:string|null; paymentEvidence:string; ruleVersion:string;documentKind?:DocumentKind|null;isTestDocument?:boolean;invoiceLines?:{lines:{description:string|null;amount:number|null;nature:string}[]}|null;allocation?:unknown;leaseConfirmation?:unknown};
const hint = (d:Doc):Hint|null => {
  try{return d.postingHintsJson?JSON.parse(d.postingHintsJson) as Hint:null;}catch{return null;}
};
const paymentNames:Record<string,string>={card:'Kortbetalning – konto ej verifierat',cash:'Kontantbetalning',unpaid_invoice:'Obetald faktura – kontrollera bokföringsmetod',bank_transfer:'Banköverföring – konto ej verifierat',unknown:'Betalningssätt saknas'};
const manualReport=(d:Doc)=>d.analysisState==='manual_akarnet';
const mayAnalyzeHint=(d:Doc)=>!manualReport(d)&&!d.postingJson&&((!d.postingHintsJson&&!d.postingHintState)||
  (d.postingHintState==='done'&&!d.postingHintStartedAt&&hint(d)?.ruleVersion==='bas-example-v1'&&!hint(d)?.expenseAccount));
const hintPending=(d:Doc)=>d.postingHintState==='queued'||d.postingHintState==='processing';
const pending = (d: Doc) => ['queued','processing'].includes(d.analysisState);
const portalLabels=(d:Doc)=>{
  const portal=currentPortalAssessment(d.portalAssessment,d.revision);
  return portal?portalAssessmentLabels(portal):null;
};
const label = (d: Doc) => portalLabels(d)?.review ?? 'Bedömning saknas';
// Form completeness is a UI affordance, not a document assessment or approval.
const hasReviewFields = (d:Doc) => !!d.period && !!d.documentDate && !!d.supplier && !!d.currency && d.grossAmount != null && d.vatAmount != null;
const money = (value: number | null, currency: string | null) => value == null ? '–' : value.toLocaleString('sv-SE', {minimumFractionDigits: 2, maximumFractionDigits: 2}) + ' ' + (currency ?? '');
const canReview = (d: Doc) => !manualReport(d) && d.status === 'needs_review' && !pending(d);
// Mirrors the server gate; the server decides.
const canPostManually = (d: Doc) => !manualReport(d) && !pending(d) && !hintPending(d) && !d.postingJson && (d.currency==null||d.currency==='SEK') &&
  (d.status==='needs_review'||d.status==='reviewed') && !hint(d)?.isTestDocument && !hint(d)?.allocation && !hint(d)?.leaseConfirmation;
type PostingOptions = { categories: PostingCategory[]; suggestEnabled: boolean };
const initial = (d: Doc): Review => ({ kind:d.kind==='other'&&hint(d)?.documentKind?hint(d)!.documentKind!:d.kind, supplier:d.supplier??'', documentDate:d.documentDate??'', month:d.period?.slice(0,7)??'', currency:d.currency??'', grossAmount:d.grossAmount==null?'':String(d.grossAmount), vatAmount:d.vatAmount==null?'':String(d.vatAmount) });
async function checked(response: Response) {
  if (response.ok) return response.json();
  const body = await response.json().catch(() => ({}));
  throw new Error(body.message || 'Kunde inte hantera underlaget (' + response.status + ').');
}
export function PeriodDocuments({ organizationId, month, refreshVersion, onReviewed, onBusy, initialDocumentId, queueMode=false, onSkip }: { organizationId: string; month: string; refreshVersion: number; onReviewed: () => void; onBusy: (busy: boolean) => void; initialDocumentId?: string; queueMode?:boolean; onSkip?:()=>void }) {
  const base = '/api/agencies/organizations/' + encodeURIComponent(organizationId) + '/documents';
  const [targetId,setTargetId]=useState(initialDocumentId);
  const openedTarget=useRef(false);
  const reviewForm=useRef<HTMLFormElement>(null);
  const focusedTarget=useRef(false);
  const reviewSubmitting=useRef(false);
  const [docs, setDocs] = useState<Doc[]>([]);
  const [filter, setFilter] = useState('');
  const [page, setPage] = useState(0);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [notice, setNotice] = useState('');
  const [selected, setSelected] = useState<Doc | null>(null);
  const [form, setForm] = useState<Review | null>(null);
  const [confirmed, setConfirmed] = useState(false);
  const [postingDoc,setPostingDoc] = useState<Doc|null>(null);
  const [reopenDoc,setReopenDoc] = useState<Doc|null>(null);
  const [reason,setReason] = useState('');
  const [expense,setExpense] = useState('');
  const [payment,setPayment] = useState('');
  const [deductible,setDeductible] = useState('');
  const [postingConfirmed,setPostingConfirmed] = useState(false);
  const [ordinaryExpense,setOrdinaryExpense] = useState(false);
  const [hintReload,setHintReload]=useState(0);
  const [placementPayment,setPlacementPayment]=useState<Record<string,string>>({});
  const [manualDoc,setManualDoc]=useState<Doc|null>(null);
  const [postingOptions,setPostingOptions]=useState<PostingOptions|null>(null);
  const openManual=async(d:Doc)=>{
    setSelected(null);setForm(null);setPostingDoc(null);setReopenDoc(null);setError('');setNotice('');
    try{
      const options=postingOptions??await checked(await fetch(base+'/manual-posting-options',{credentials:'include',cache:'no-store'})) as PostingOptions;
      setPostingOptions(options);setManualDoc(d);
    }catch(e){setError(e instanceof Error?e.message:'Kunde inte öppna konteringen.');}
  };
  useEffect(() => {
    let live = true;
    const abort = new AbortController();
    setLoading(true); setError(''); setDocs([]); setSelected(null); setForm(null); setConfirmed(false); setPostingDoc(null); setReopenDoc(null); setManualDoc(null);
    const params = new URLSearchParams({page:String(page), month, status:filter});
    if(targetId)params.set('documentId',targetId);
    fetch(base + '?' + params, { credentials: 'include', cache: 'no-store', signal: abort.signal }).then(checked)
      .then(rows => {
        if (!live) return;
        const documents=rows as Doc[];
        setDocs(documents);
        if(targetId&&!openedTarget.current){
          const target=documents.find(d=>d.id===targetId);
          if(target&&canReview(target)){openedTarget.current=true;setSelected(target);setForm(initial(target));}
          else {openedTarget.current=true;setNotice('Underlaget har ändrats eller kan inte längre granskas. Återgå till kön för aktuella uppgifter.');}
        }
      })
      .catch(e => { if (live) setError(e instanceof Error ? e.message : 'Kunde inte läsa dokument.'); })
      .finally(() => { if (live) setLoading(false); });
    return () => { live = false; abort.abort(); };
  }, [base,page,refreshVersion,month,filter,hintReload,targetId]);
  useEffect(()=>{if(busy||selected||postingDoc||reopenDoc||manualDoc||!docs.some(hintPending))return;const timer=window.setTimeout(()=>setHintReload(v=>v+1),4000);return()=>window.clearTimeout(timer);},[docs,busy,selected,postingDoc,reopenDoc,manualDoc]);
  useEffect(()=>{
    if(initialDocumentId&&selected?.id===initialDocumentId&&!focusedTarget.current){
      focusedTarget.current=true;
      reviewForm.current?.focus();
      reviewForm.current?.scrollIntoView({block:'start'});
    }
  },[initialDocumentId,selected]);
  const review = async () => {
    if (!selected || !form || !confirmed || busy || reviewSubmitting.current) return;
    const gross = Number(form.grossAmount.replace(',','.'));
    const vat = Number(form.vatAmount.replace(',','.'));
    if (!form.grossAmount.trim() || !form.vatAmount.trim() || !Number.isFinite(gross) || !Number.isFinite(vat)) {
      setError('Ange totalbelopp och moms från originalet.'); return;
    }
    reviewSubmitting.current=true;
    setBusy(true); onBusy(true); setError(''); setNotice('');
    try {
      const { token } = await checked(await fetch('/api/auth/csrf', { credentials:'include', cache:'no-store' }));
      await checked(await fetch(base + '/' + encodeURIComponent(selected.id) + '/review', { method:'POST', credentials:'include',
        headers:{ 'Content-Type':'application/json', 'X-Taxora-CSRF':token }, body:JSON.stringify({ ...form, grossAmount:gross, vatAmount:vat, revision:selected.revision, confirmed:true }) }));
      setNotice('Underlaget har granskats. Det är inte bokfört.');
      setPage(0); onReviewed();
    } catch(e) { setError(e instanceof Error ? e.message : 'Granskningen misslyckades.'); }
    finally { reviewSubmitting.current=false;setBusy(false); onBusy(false); }
  };
  const change = (key: keyof Review, value: string) => { setConfirmed(false); setForm(old => old ? { ...old, [key]:value } : old); };
  const open = (d:Doc) => { setPostingDoc(null);setReopenDoc(null);setManualDoc(null);setSelected(d); setForm(initial(d)); setConfirmed(false); setError(''); setNotice(''); };
  const mutate = async (d:Doc, action:string, body:object) => {
    if(busy)return;
    setBusy(true);onBusy(true);setError('');setNotice('');
    try{
      const {token}=await checked(await fetch('/api/auth/csrf',{credentials:'include',cache:'no-store'}));
      const result=await checked(await fetch(base+'/'+encodeURIComponent(d.id)+'/'+action,{method:'POST',credentials:'include',
        headers:{'Content-Type':'application/json','X-Taxora-CSRF':token},body:JSON.stringify({...body,revision:d.revision})}));
      setNotice(result.message);setPage(0);onReviewed();
    }catch(e){setError(e instanceof Error?e.message:'Åtgärden misslyckades.');}
    finally{setBusy(false);onBusy(false);}
  };
  const openPosting=(d:Doc)=>{
    setSelected(null);setForm(null);setReopenDoc(null);setManualDoc(null);setPostingDoc(d);setError('');setNotice('');
    const proposal=hint(d);
    setExpense(proposal?.expenseAccount??'');setPayment('');
    // Full input VAT is a preliminary fuel example only; human confirms actual deduction.
    setDeductible(proposal?.category==='fuel'&&d.currency==='SEK'&&d.vatAmount!=null&&d.vatAmount>=0?String(d.vatAmount):d.vatAmount===0?'0':'');setPostingConfirmed(false);setOrdinaryExpense(false);
  };
  const openReopen=(d:Doc)=>{setSelected(null);setForm(null);setPostingDoc(null);setReopenDoc(d);setReason('');setError('');};
  const readyPlacements=docs.filter(d=>d.placement?.state==='proposed'&&canReview(d)).length;
  const acceptAllPlacements=async()=>{
    if(busy)return;
    setBusy(true);onBusy(true);setError('');setNotice('');
    try{
      const {token}=await checked(await fetch('/api/auth/csrf',{credentials:'include',cache:'no-store'}));
      const result=await checked(await fetch(base+'/placements/accept-all',{method:'POST',credentials:'include',
        headers:{'Content-Type':'application/json','X-Taxora-CSRF':token},body:JSON.stringify({confirmed:true})}));
      setNotice(result.message);setPage(0);onReviewed();
    }catch(e){setError(e instanceof Error?e.message:'Åtgärden misslyckades.');}
    finally{setBusy(false);onBusy(false);}
  };
  const ordinarySupported=!!postingDoc&&postingDoc.currency==='SEK'&&['receipt','invoice'].includes(postingDoc.kind)&&
    postingDoc.grossAmount!=null&&postingDoc.grossAmount>0&&postingDoc.vatAmount!=null&&postingDoc.vatAmount>=0&&postingDoc.vatAmount<=postingDoc.grossAmount;
  const vat=Number(deductible.replace(',','.'));
  const validVat=!!deductible.trim()&&Number.isFinite(vat)&&vat>=0&&vat<=(postingDoc?.vatAmount??-1)&&vat<(postingDoc?.grossAmount??0)&&Math.abs(vat*100-Math.round(vat*100))<0.000001;
  const saved=postingDoc?.postingJson?JSON.parse(postingDoc.postingJson) as {lines:{account:string;debit:number;credit:number}[]}:null;
  const rows=saved?.lines??(postingDoc&&validVat?[{account:expense||'Kostnadskonto',debit:(postingDoc.grossAmount??0)-vat,credit:0},...(vat>0?[{account:'2641',debit:vat,credit:0}]:[]),{account:payment||'Motkonto',debit:0,credit:postingDoc.grossAmount??0}]:[]);
  return <section className="agency-period-documents" aria-label={month === 'unassigned' ? 'Underlag utan månad' : 'Bokföringsunderlag'}>
    {!queueMode&&<div className="agency-portal-section-heading">
      <h4>{month === 'unassigned' ? 'Underlag utan månad' : 'Bokföringsunderlag'}</h4>
      {targetId?<button type="button" className="portal-minor-action" disabled={busy} onClick={()=>{setTargetId(undefined);setPage(0);}}>Visa alla underlag i perioden</button>:<label className="agency-period-filter">Granskning <select value={filter} disabled={busy} onChange={e=>{setFilter(e.target.value);setPage(0);}}><option value="">Alla</option><option value="pending">Ej granskade</option><option value="reviewed">Granskade</option></select></label>}
      {readyPlacements>1&&<button type="button" className="agency-primary agency-small" disabled={busy} onClick={()=>void acceptAllPlacements()}>Godkänn alla {readyPlacements} placeringar</button>}
    </div>}
    {error && <p role="alert" className="portal-feedback portal-feedback-error">{error}</p>}
    {notice && <p role="status" className="portal-feedback">{notice}</p>}
    {loading ? <p role="status">Hämtar underlag …</p> : queueMode ? (!selected&&<p>Underlaget kan inte längre granskas i denna vy.</p>) : !docs.length ? <p>Inga underlag i detta urval.</p> : <div className="agency-table-wrap"><table className="agency-table">
      <thead><tr><th>Underlag</th><th>Datum</th><th>Belopp inkl. moms</th><th>Moms</th><th>Status</th><th>Åtgärd</th></tr></thead>
      <tbody>{docs.map(d=><tr key={d.id}><td><strong>{d.supplier || d.fileName}</strong><span className="agency-client-contact">{manualReport(d)?"Manuellt uppladdad Åkarnet-rapport":kindLabels[d.kind]} · {d.fileName}</span>{manualReport(d)&&<span className="agency-client-contact">Ej verifierad mot Åkarnet-kontot. Får inte konteras här.</span>}{!manualReport(d)&&!d.postingJson&&<span className="agency-client-contact">{portalLabels(d)?portalLabels(d)!.category+' · '+portalLabels(d)!.classification:'Bedömning saknas'}</span>}{d.placement&&<span className="agency-placement-badge">{d.placement.checkedByTaxora?'Kontrollerat av Taxora':'Placerad automatiskt'}: {d.placement.label} · {d.placement.deductibleVat>0?'avdragsgill moms '+money(d.placement.deductibleVat,'SEK'):'ingen avdragsgill moms'}</span>}</td>
        <td>{manualReport(d)?(d.period?monthLabel(d.period.slice(0,7))+' (preliminär)':'Period okänd'):(d.documentDate ?? 'Datum saknas')}</td>
        <td>{money(d.grossAmount,d.currency)}</td><td>{money(d.vatAmount,d.currency)}</td><td><span className={'agency-period-status ' + (d.status === 'reviewed' ? 'is-complete' : pending(d) ? '' : 'is-pending')}>{label(d)}</span></td>
        <td className="agency-doc-action-cell"><div className="agency-doc-actions">
          {d.booking&&<PaymentConfirmationCard key={d.id+':'+d.revision} id={d.id} revision={d.revision} kind={d.kind} documentDate={d.documentDate}
            booking={d.booking} endpoint={base+'/'+encodeURIComponent(d.id)+'/confirm-payment'} onChanged={message=>{setNotice(message);setPage(0);onReviewed();}}/>}
          {d.placement&&canReview(d)&&<div className="agency-placement-actions">
            {d.placement.state==='needs_payment_answer'&&<label>Betalt från<select value={placementPayment[d.id]??''} disabled={busy} onChange={e=>setPlacementPayment(p=>({...p,[d.id]:e.target.value}))}><option value="">Välj</option>{placementPayments(d.placement.paymentEvidence).map(([v,l])=><option key={v} value={v}>{l}</option>)}</select></label>}
            <button type="button" className="agency-primary agency-small" disabled={busy||(d.placement.state==='needs_payment_answer'&&!placementPayment[d.id])}
              onClick={()=>void mutate(d,'placement/accept',{proposalId:d.placement!.id,payment:placementPayment[d.id]||null,confirmed:true})}>Godkänn placering</button>
            <button type="button" className="portal-minor-action agency-small" disabled={busy}
              onClick={()=>void mutate(d,'placement/reject',{proposalId:d.placement!.id,confirmed:true})}>Stämmer inte</button>
          </div>}
          {canReview(d) && <button type="button" disabled={busy} className="agency-doc-main-action" onClick={()=>open(d)}>{hasReviewFields(d)?'Granska & kontera':'Komplettera'}</button>}
          {d.status==='reviewed'&&<button type="button" className="agency-doc-main-action" disabled={busy||hintPending(d)} onClick={()=>openPosting(d)}>{d.postingJson?'Visa kontering':'Kontera'}</button>}
          {canPostManually(d)&&<button type="button" className="agency-doc-main-action" disabled={busy} onClick={()=>void openManual(d)}>Kontera och gör klart</button>}
          <div className="agency-doc-secondary-actions">
            <a href={base+'/'+encodeURIComponent(d.id)+'/original'} download><svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d="M12 3v12m-5-5 5 5 5-5M4 16v5h16v-5"/></svg>Ladda ned original</a>
            {d.status==='reviewed'&&<button type="button" disabled={busy} onClick={()=>openReopen(d)}><svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d="M3 12a9 9 0 1 1 2.6 6.4M3 5v7h7"/></svg>Återöppna</button>}
            {!pending(d)&&mayAnalyzeHint(d)&&<button type="button" disabled={busy} onClick={()=>void mutate(d,'posting-hint',{})}>{d.postingHintState==='done'?'Analysera igen':'Analysera kostnadstyp'}</button>}
          </div></div></td></tr>)}</tbody></table></div>}
    {selected && form && <form ref={reviewForm} tabIndex={-1} className="agency-review-form" onSubmit={e=>{e.preventDefault();void review();}}>
      <div className="agency-portal-section-heading"><div><h3>Granska underlag</h3><p>{selected.fileName}</p></div>{!queueMode&&<button type="button" className="portal-minor-action agency-small" disabled={busy} onClick={()=>{setSelected(null);setForm(null);}}>Stäng</button>}</div>
      <p>Jämför med originalet. Rätta endast det som inte stämmer. Originalfilen förändras inte.</p>
      <div className="agency-review-split"><AgencyOriginalPreview key={selected.id} url={base+'/'+encodeURIComponent(selected.id)+'/original'} fileName={selected.fileName}/><div className="agency-review-editor">
      {hint(selected)?.isTestDocument&&<p><strong>Fiktiv testdata – inte ett giltigt bokföringsunderlag.</strong></p>}
      {portalLabels(selected)&&<p>{portalLabels(selected)!.category} · {portalLabels(selected)!.classification} · {portalLabels(selected)!.review}</p>}
      {hint(selected)?.expenseAccount?<div className="agency-period-report"><div><strong>{hint(selected)?.ruleVersion==='support-manual-v1'?'Manuellt kostnadsförslag':'Automatiskt konteringsförslag'} · {hint(selected)!.expenseAccount} – {categoryNames[hint(selected)!.category]}</strong><p>{hint(selected)?.evidence} · {paymentNames[hint(selected)!.paymentEvidence]}</p><small>Godkänn dokumentuppgifterna före konteringen. Betalningskonto måste verifieras.</small></div></div>:<p>Inget automatiskt kostnadskonto tillgängligt. {mayAnalyzeHint(selected)?'Analysera kostnadstyp från dokumentlistan eller kontera manuellt.':'Manuell kontering behövs.'}</p>}
      <fieldset disabled={busy} className="agency-review-fields">
        <label>Leverantör<input required maxLength={250} value={form.supplier} onChange={e=>change('supplier',e.target.value)}/></label>
        <label>Dokumenttyp<select value={form.kind} onChange={e=>change('kind',e.target.value)}>{Object.entries(kindLabels).map(([k,v])=><option key={k} value={k}>{v}</option>)}</select></label>
        <label>Dokumentdatum<input required type="date" value={form.documentDate} onChange={e=>{const value=e.target.value;setConfirmed(false);setForm(old=>old?{...old,documentDate:value,month:(!old.month||old.month===old.documentDate.slice(0,7))?value.slice(0,7):old.month}:old);}}/></label>
        <label>Underlagsmånad<input required type="month" value={form.month} onChange={e=>change('month',e.target.value)}/></label>
        <label>Totalt inkl. moms<input required inputMode="decimal" value={form.grossAmount} onChange={e=>change('grossAmount',e.target.value)}/></label>
        <label>Moms enligt original<input required inputMode="decimal" value={form.vatAmount} onChange={e=>change('vatAmount',e.target.value)}/></label>
        <label>Valuta (ISO-kod)<input required minLength={3} maxLength={3} value={form.currency} onChange={e=>change('currency',e.target.value.toUpperCase())}/></label>
      </fieldset>
      <label className="agency-inline-check"><input type="checkbox" checked={confirmed} disabled={busy} onChange={e=>setConfirmed(e.target.checked)}/> Jag har kontrollerat uppgifterna mot originalet.</label>
      <p>Granskning kan återöppnas av byrån. Därefter kan konteringsförslaget godkännas.</p>
      {error && <p role="alert" className="portal-feedback portal-feedback-error">{error}</p>}
      <div className="agency-review-actions">{queueMode&&<button type="button" className="portal-minor-action" disabled={busy} onClick={()=>{if(reviewSubmitting.current)return;if(JSON.stringify(form)!==JSON.stringify(initial(selected))&&!window.confirm('Hoppa över och förkasta osparade ändringar?'))return;onSkip?.();}}>Hoppa över</button>}<button type="submit" className="agency-primary" disabled={busy||!confirmed}>{busy?'Sparar …':queueMode?'Godkänn och nästa':'Godkänn granskning'}</button></div>
      </div></div>
    </form>}
    {queueMode&&!loading&&!selected&&<button className="portal-minor-action" type="button" disabled={busy} onClick={onSkip}>Gå vidare utan att godkänna</button>}
    {reopenDoc&&<form className="agency-review-form" onSubmit={e=>{e.preventDefault();void mutate(reopenDoc,'reopen',{reason});}}>
      <h3>Återöppna underlag</h3><p>Granskning och eventuell kontering återställs. Tidigare uppgifter bevaras i historiken.</p>
      <label>Orsak<input className="agency-posting-input" required maxLength={500} value={reason} onChange={e=>setReason(e.target.value)} disabled={busy}/></label>
      <div className="agency-row-actions"><button className="agency-primary" disabled={busy||!reason.trim()} type="submit">Återöppna underlag</button><button className="portal-minor-action" disabled={busy} type="button" onClick={()=>setReopenDoc(null)}>Avbryt</button></div>
    </form>}
    {manualDoc&&postingOptions&&<section className="agency-review-form">
      <div className="agency-portal-section-heading"><div><h3>Kontera och gör klart</h3><p>{manualDoc.supplier||manualDoc.fileName} · {money(manualDoc.grossAmount,manualDoc.currency)}</p></div><button type="button" className="portal-minor-action agency-small" disabled={busy} onClick={()=>setManualDoc(null)}>Stäng</button></div>
      <div className="agency-review-split"><AgencyOriginalPreview key={manualDoc.id} url={base+'/'+encodeURIComponent(manualDoc.id)+'/original'} fileName={manualDoc.fileName}/>
        <ManualPostingForm key={manualDoc.revision} endpoint={base+'/'+encodeURIComponent(manualDoc.id)+'/manual-posting'} learnMode={postingOptions.suggestEnabled?'suggest':null} categories={postingOptions.categories}
          source={{id:manualDoc.id,revision:manualDoc.revision,kind:manualDoc.kind,supplier:manualDoc.supplier,documentDate:manualDoc.documentDate,period:manualDoc.period,grossAmount:manualDoc.grossAmount,vatAmount:manualDoc.vatAmount,category:hint(manualDoc)?.category,lines:hint(manualDoc)?.invoiceLines?.lines}}
          onDone={message=>{setManualDoc(null);setNotice(message);setPage(0);onReviewed();}}/></div>
    </section>}
    {postingDoc&&<section className="agency-review-form">
      <div className="agency-portal-section-heading"><div><h3>Konteringsförslag</h3><p>{postingDoc.supplier||postingDoc.fileName} · {money(postingDoc.grossAmount,postingDoc.currency)}</p></div><button type="button" className="portal-minor-action agency-small" disabled={busy} onClick={()=>setPostingDoc(null)}>Stäng</button></div>
      {hint(postingDoc)?.isTestDocument&&<p><strong>Fiktiv testdata – inte ett giltigt bokföringsunderlag.</strong></p>}
      <p>Uppgifterna är granskade mot originalet. <a href={base+'/'+encodeURIComponent(postingDoc.id)+'/original'} download>Ladda ned original</a></p>
      {saved?<p className="agency-period-status is-complete">Kontering godkänd</p>:!ordinarySupported?<p role="status">Detta underlag kräver avancerad kontering. Använd "Kontera och gör klart" för billån.</p>:<>
        <p>Enkel kontering för vanliga kostnader i SEK. AI föreslår kostnadskonto när inköpet är tydligt. Kontrollera kontoplan, betalning och moms.</p>
        {hint(postingDoc)?.expenseAccount?<div className="agency-period-report-detail"><strong>{hint(postingDoc)?.ruleVersion==='support-manual-v1'?'Manuellt kostnadsförslag':'Automatiskt konteringsförslag'} · {categoryNames[hint(postingDoc)!.category]}</strong><p>{hint(postingDoc)?.evidence} · {paymentNames[hint(postingDoc)!.paymentEvidence]}</p>{hint(postingDoc)?.category==='fuel'&&<p>Moms från kvittot är förifylld som preliminärt förslag om full avdragsrätt. Ändra vid behov.</p>}</div>:<p>AI har inget säkert kostnadskonto. Kontera manuellt.</p>}
        <fieldset className="agency-review-fields" disabled={busy}>
          <label>Kostnadskonto<select value={expense} onChange={e=>{setExpense(e.target.value);setPostingConfirmed(false);}}><option value="">Välj kostnadskonto</option>{[['5611','Drivmedel'],['5612','Försäkring'],['5613','Reparation'],['5615','Leasing'],['5616','Trängselskatt'],['5619','Övriga bilkostnader'],['6212','Mobiltelefon'],['6530','Redovisningstjänster']].map(([a,b])=><option key={a} value={a}>{a} – {b}</option>)}</select></label>
          <label>Betalning / motkonto<select value={payment} onChange={e=>{setPayment(e.target.value);setPostingConfirmed(false);}}><option value="">Välj motkonto</option><option value="1930">1930 – Företagskonto</option><option value="2440">2440 – Leverantörsskulder</option></select></label>
          <label>Avdragsgill moms (SEK)<input inputMode="decimal" value={deductible} onChange={e=>{setDeductible(e.target.value);setPostingConfirmed(false);}} placeholder="Ange verifierat belopp"/></label>
        </fieldset>
        <p>Moms enligt original: {money(postingDoc.vatAmount,'SEK')}. Ange 0 om ingen moms får dras av.</p>
      </>}
      {rows.length>0&&<div className="agency-table-wrap"><table className="agency-table agency-posting-table"><thead><tr><th>Konto</th><th>Debet</th><th>Kredit</th></tr></thead><tbody>{rows.map((r,i)=><tr key={i}><td>{r.account}</td><td>{money(r.debit,'SEK')}</td><td>{money(r.credit,'SEK')}</td></tr>)}<tr><td><strong>Totalt</strong></td><td>{money(rows.reduce((s,r)=>s+r.debit,0),'SEK')}</td><td>{money(rows.reduce((s,r)=>s+r.credit,0),'SEK')}</td></tr></tbody></table></div>}
      {!saved&&ordinarySupported&&<>
        <label className="agency-inline-check"><input type="checkbox" checked={ordinaryExpense} disabled={busy} onChange={e=>setOrdinaryExpense(e.target.checked)}/> Detta är en vanlig kostnad, inte amortering, investering eller annan avancerad transaktion.</label>
        <label className="agency-inline-check"><input type="checkbox" checked={postingConfirmed} disabled={busy} onChange={e=>setPostingConfirmed(e.target.checked)}/> Konton, betalningssätt, bokföringsmetod och momsavdrag är kontrollerade.</label>
        <button type="button" className="agency-primary" disabled={busy||!expense||!payment||!validVat||!ordinaryExpense||!postingConfirmed} onClick={()=>void mutate(postingDoc,'posting',{expenseAccount:expense,paymentAccount:payment,deductibleVat:vat,confirmed:true})}>Godkänn kontering</button>
      </>}
      {saved&&<button className="portal-minor-action" type="button" disabled={busy} onClick={()=>openReopen(postingDoc)}>Återöppna underlag</button>}
    </section>}
    {!queueMode&&(page>0 || docs.length===100) && <div className="agency-row-actions"><button className="portal-minor-action agency-small" type="button" disabled={busy||loading||page===0} onClick={()=>setPage(v=>v-1)}>Föregående</button><span>Sida {page+1}</span><button className="portal-minor-action agency-small" type="button" disabled={busy||loading||docs.length<100} onClick={()=>setPage(v=>v+1)}>Nästa</button></div>}
  </section>;
}

type Count = { period: string | null; total: number; reviewed: number; posted: number; analyzing: number };
type Report = { id: string; period: string; source: string; status: string };
type SalesLine = {account:string;debit:number;credit:number};
type SalesView = {state:'approved'|'stale'|'empty'|'ready'|'blocked';revision:string|null;sourceDocumentId:string|null;
  gross:number|null;net:number|null;vat:number|null;approved:{paymentAccount:string;lines:SalesLine[]}|null;message:string};
type AgencyReportDetails = ReportDetails & {salesPosting?:SalesView|null;salesBooking?:number|null};
type Overview = { counts: Count[]; reports: Report[]; pushAvailable?:boolean; reminders?:{month:string;retryAt:string}[] };

const currentYear = () => new Intl.DateTimeFormat('sv-SE',{year:'numeric',timeZone:'Europe/Stockholm'}).format(new Date());
export function AgencyDocuments({ organizationId, customerId, initialMonth, initialDocumentId }: { organizationId:string; customerId:string; initialMonth?:string; initialDocumentId?:string }) {
  const [reminders,setReminders] = useState<Record<string,{ message:string; retryAt?:string; error?:boolean }>>({});
  const [sendingMonth,setSendingMonth] = useState<string|null>(null);
  const [clock,setClock] = useState(Date.now);
  useEffect(()=>{const timer=window.setInterval(()=>setClock(Date.now()),1000);return()=>window.clearInterval(timer);},[]);
  const remind = async (month:string) => {
    if(sendingMonth||!window.confirm('Skicka en påminnelse om rapport för '+monthLabel(month)+'?'))return;
    setSendingMonth(month);
    try { const result=await pushApi.remind(customerId,organizationId,month);setReminders(old=>({...old,[month]:result}));setClock(Date.now()); }
    catch(e){setReminders(old=>({...old,[month]:{message:e instanceof Error?e.message:'Påminnelsen kunde inte skickas.',error:true}}));}
    finally{setSendingMonth(null);}
  };
  const [overview,setOverview] = useState<Overview|null>(null);
  const [reportDetails,setReportDetails] = useState<Record<string,AgencyReportDetails>>({});
  const [year,setYear] = useState(()=>initialMonth&&initialMonth!=='unassigned'?initialMonth.slice(0,4):currentYear());
  const [expanded,setExpanded] = useState<string|null>(initialMonth??null);
  const [refreshVersion,setRefreshVersion] = useState(0);
  const [loading,setLoading] = useState(true);
  const [busy,setBusy] = useState(false);
  const [error,setError] = useState('');
  const [notice,setNotice] = useState('');
  useEffect(()=>{
    let live=true; const abort=new AbortController();
    setLoading(true);setError('');
    fetch('/api/agencies/organizations/'+encodeURIComponent(organizationId)+'/documents/periods?customerId='+encodeURIComponent(customerId),{credentials:'include',cache:'no-store',signal:abort.signal})
      .then(checked).then((result:Overview)=>{
        if(!live)return;
        setOverview(result);
        setReminders(old=>{
          const next={...old};
          for(const r of result.reminders??[])next[r.month]={message:'Påminnelse skickad.',retryAt:r.retryAt};
          return next;
        });
        const years=[...result.counts.flatMap(c=>c.period?[c.period.slice(0,4)]:[]),...result.reports.map(r=>r.period.slice(0,4))];
        setYear(old=>initialMonth||years.includes(old)||!years.length?old:[...years].sort().reverse()[0]);
      }).catch(e=>{if(live){setOverview(null);setError(e instanceof Error?e.message:'Kunde inte läsa bokföringsperioderna.');}})
      .finally(()=>{if(live)setLoading(false);});
    return ()=>{live=false;abort.abort();};
  },[organizationId,customerId,refreshVersion,initialMonth]);
  useEffect(()=>{
    let live=true; const abort=new AbortController();
    setReportDetails({});
    const reports=overview?.reports.filter(r=>r.period.startsWith(year+'-'))??[];
    let next=0;
    const read=async()=>{
      while(live&&next<reports.length){
        const r=reports[next++];
        try {
          const detail:AgencyReportDetails=await checked(await fetch('/api/agencies/organizations/'+encodeURIComponent(organizationId)+'/documents/reports/'+encodeURIComponent(r.id)+'/details',{credentials:'include',cache:'no-store',signal:abort.signal}));
          if(live)setReportDetails(old=>({...old,[r.id]:detail}));
        } catch {if(live)setReportDetails(old=>({...old,[r.id]:{status:'pending_review',summary:null,hasFile:false}}));}
      }
    };
    void Promise.all(Array.from({length:Math.min(3,reports.length)},read));
    return ()=>{live=false;abort.abort();};
  },[overview,year,organizationId]);
  const reportReady=(r:Report)=>reportStatus(reportDetails[r.id]?.status??'validating').completed;
  const periods = [...new Set([...(initialMonth&&initialMonth!=='unassigned'?[initialMonth]:[]),...(overview?.counts.flatMap(c=>c.period?[c.period.slice(0,7)]:[])??[]),...(overview?.reports.map(r=>r.period.slice(0,7))??[])])].sort().reverse();
  const years = [...new Set([currentYear(),...periods.map(p=>p.slice(0,4))])].sort().reverse();
  const unassigned = overview?.counts.find(c=>c.period===null);
  const refresh = () => { setRefreshVersion(v=>v+1); };
  const reviewed = () => { setNotice('Underlagen har uppdaterats.');refresh(); };
  const toggle = (month:string) => {if(!busy){setExpanded(old=>old===month?null:month);setNotice('');}};
  return <section className="agency-document-panel" aria-label="Bokföringsperioder">
    <div className="agency-portal-section-heading"><div><h3>Bokföringsunderlag</h3><p>Månadsrapporter, kvitton och fakturor samlade per period.</p></div>
      <button className="portal-minor-action agency-small" type="button" disabled={busy||loading} onClick={()=>{setNotice('');refresh();}}>Uppdatera</button>
    </div>
    {error && <p role="alert" className="portal-feedback portal-feedback-error">{error}</p>}
    {notice && <p role="status" className="portal-feedback">{notice}</p>}
    {loading && !overview && <p role="status">Hämtar bokföringsperioder …</p>}
    {overview && <>
      {(!!unassigned?.total||initialMonth==='unassigned') && <div className="agency-period-card agency-period-attention">
        <button type="button" className="agency-period-toggle" aria-expanded={expanded==='unassigned'} disabled={busy} onClick={()=>toggle('unassigned')}>
          <span><strong>Behöver kompletteras</strong><small>{unassigned?.total??0} underlag utan månad{(unassigned?.analyzing??0)>0?' · '+unassigned?.analyzing+' analyseras':''}</small></span><svg className="agency-period-chevron" aria-hidden="true" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round"><path d="m6 9 6 6 6-6"/></svg>
        </button>
        {expanded==='unassigned'&&<div className="agency-period-content"><PeriodDocuments key="unassigned" organizationId={organizationId} month="unassigned" initialDocumentId={initialMonth==='unassigned'?initialDocumentId:undefined} refreshVersion={refreshVersion} onReviewed={reviewed} onBusy={setBusy}/></div>}
      </div>}
      <div className="agency-period-toolbar"><strong>Bokföringsperioder</strong><label>År <select value={year} disabled={busy} onChange={e=>{setYear(e.target.value);setExpanded(null);setNotice('');}}>{years.map(y=><option key={y}>{y}</option>)}</select></label></div>
      {!periods.some(p=>p.startsWith(year+'-')) && <p className="agency-portal-empty">Inga bokföringsunderlag för {year}.</p>}
      {periods.filter(p=>p.startsWith(year+'-')).map(month=>{
        const count=overview.counts.find(c=>c.period?.slice(0,7)===month);
        const reports=overview.reports.filter(r=>r.period.slice(0,7)===month);
        const total=count?.total??0, done=count?.reviewed??0, posted=count?.posted??0;
        const isOpen=expanded===month;
        const reminder=reminders[month];
        const coolingDown=!!reminder?.retryAt&&Date.parse(reminder.retryAt)>clock;
        return <div className="agency-period-card" key={month}>
          <div className="agency-period-header">
          <button className="agency-period-toggle" type="button" disabled={busy} aria-expanded={isOpen} onClick={()=>toggle(month)}>
            <span className="agency-period-title"><svg viewBox="0 0 24 24" width="22" height="22" fill="none" stroke="currentColor" strokeWidth="1.7" aria-hidden="true"><rect x="3" y="5" width="18" height="16" rx="2"/><path d="M7 3v4M17 3v4M3 10h18"/></svg><span><strong>{monthLabel(month)}</strong><small>{total} underlag · {done} granskade · {posted} konterade</small></span></span>
            <span className="agency-period-header-status"><span className={'agency-period-status '+(reports.length>0&&reports.every(reportReady)?'is-complete':'')}>{reports.length===0?'Rapport saknas':reports.every(reportReady)?'Rapport klar':reports.some(r=>!reportDetails[r.id])?'Kontrollerar rapport':'Rapport ej klar'}</span><span className={'agency-period-status '+(total>0&&done===total?'is-complete':total>done?'is-pending':'')}>{total===0?'Inga dokument':posted===total?'Kontering godkänd':done===total?'Granskade':'Pågående'}</span></span>
            <svg className="agency-period-chevron" aria-hidden="true" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round"><path d="m6 9 6 6 6-6"/></svg>
          </button>
          {reports.length===0&&<button type="button" className="agency-reminder-button" disabled={busy||!!sendingMonth||coolingDown||overview.pushAvailable===false} onClick={()=>void remind(month)}><svg viewBox="0 0 24 24" width="17" height="17" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d="M18 8a6 6 0 0 0-12 0c0 7-3 7-3 9h18c0-2-3-2-3-9M10 21h4"/></svg>{sendingMonth===month?'Skickar …':coolingDown?'Påminnelse skickad':overview.pushAvailable===false?'Notiser ej aktiverade':'Påminn kund'}</button>}
          </div>
          {reports.length===0&&reminder?.message&&<p className={'agency-reminder-feedback '+(reminder.error?'is-error':'')} role={reminder.error?'alert':'status'}>{reminder.message}</p>}
          {isOpen && <div className="agency-period-content">
            <h4>Redovisningscentral</h4>
            {reports.length===0?<p className="agency-portal-empty">Ingen månadsrapport för perioden.</p>:reports.map(r=>{
              const detail=reportDetails[r.id], summary=detail?.summary, status=reportStatus(detail?.status??'validating');
              return <div className="agency-period-report agency-period-report-detail" key={r.id}>
                <div className="agency-period-report-top"><svg width="25" height="25" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" aria-hidden="true"><path d="M6 3h8l4 4v14H6zM14 3v5h4M9 12h6M9 16h6"/></svg><span><strong>{r.source.toLowerCase()==='akarnet'?'Åkarnet':r.source}</strong><small>Månadsrapport · {monthLabel(month)}</small></span><span className={'agency-period-status '+(status.completed?'is-complete':'')}>{status.label}</span></div>
                {r.source.toLowerCase()==='akarnet'&&<div className="agency-report-metrics"><span><small>Körpass</small><strong>{summary?.shiftCount??'–'}</strong></span><span><small>Totalt inkört</small><strong>{money(summary?.paidGross??null,'kr')}</strong></span><span><small>Moms (6 %)</small><strong>{money(summary?.paidVat??null,'kr')}</strong></span></div>}
                {detail?.manualUpload&&<p>Manuellt uppladdad rapport. Kontrollera att den tillhör företaget och täcker hela månaden.</p>}
                 {detail?.hasFile&&<a className="agency-report-download" href={'/api/agencies/organizations/'+encodeURIComponent(organizationId)+'/documents/reports/'+encodeURIComponent(r.id)+'/file'} download>{detail?.manualUpload ? 'Ladda ned original (kan omfatta flera månader)' : 'Ladda ned Excel-underlag'}</a>}
                {r.source==='akarnet'&&<SalesWorkspace key={r.id+':'+(detail?.salesPosting?.revision??'initial')+':'+(detail?.salesPosting?.sourceDocumentId??'none')}
                  organizationId={organizationId} reportId={r.id} sales={detail?.salesPosting} booking={detail?.salesBooking??null} manualUpload={!!detail?.manualUpload} busy={busy} onBusy={setBusy} onChanged={reviewed}/>} 
              </div>;
            })}

            <div className="agency-posting-progress"><div className="agency-period-progress"><span>{done} av {total} underlag granskade</span>{total>0&&<progress aria-label="Granskade dokument" value={done} max={total}/>}</div><div className="agency-period-progress"><span>{posted} av {total} konteringar godkända</span>{total>0&&<progress aria-label="Godkända konteringar" value={posted} max={total}/>}</div></div>
            <PeriodDocuments key={month} organizationId={organizationId} month={month} initialDocumentId={initialMonth===month?initialDocumentId:undefined} refreshVersion={refreshVersion} onReviewed={reviewed} onBusy={setBusy}/>
            <ExportReadiness organizationId={organizationId} month={month} refreshVersion={refreshVersion} reportsReady={reports.length>0&&reports.every(reportReady)} salesReady={reports.length>0&&reports.every(r=>['approved','empty'].includes(reportDetails[r.id]?.salesPosting?.state??''))}/>
          </div>}
        </div>;
      })}
      <p className="agency-period-footnote">Godkända underlag bokförs som verifikationer. Export är inte aktiverad ännu.</p>
    </>}
  </section>;
}

function ExportReadiness({organizationId,month,refreshVersion,reportsReady,salesReady}:{organizationId:string;month:string;refreshVersion:number;reportsReady:boolean;salesReady:boolean}){
  const [gate,setGate]=useState<{canExport:boolean;count:number;reviewed:number;posted:number;unassigned:number;message:string}|null>(null);
  useEffect(()=>{let live=true;const abort=new AbortController();setGate(null);
    fetch('/api/agencies/organizations/'+encodeURIComponent(organizationId)+'/documents/export-readiness?month='+encodeURIComponent(month),{credentials:'include',cache:'no-store',signal:abort.signal}).then(checked).then(value=>{if(live)setGate(value);}).catch(()=>{if(live)setGate(null);});
    return()=>{live=false;abort.abort();};
  },[organizationId,month,refreshVersion]);
  return <section className="agency-export-panel"><h4>Bokföringsexport</h4>
    <ul><li>{reportsReady?'✓':'○'} Månadsrapport verifierad</li><li>{gate&&gate.count===gate.reviewed?'✓':'○'} Underlag granskade</li><li>{gate&&gate.count===gate.posted?'✓':'○'} Konteringsförslag godkända</li><li>{gate&&gate.unassigned===0?'✓':'○'} Inga underlag utan månad</li><li>{salesReady?'✓':'○'} Försäljningskontering godkänd eller verifierat tom</li><li>○ Avstämning, verifikationsdatum, kontoplan, export- och dubblettkontroller</li></ul>
    <button type="button" className="portal-minor-action" disabled>Exportera SIE4</button><p>{gate?.message??'Exportspärren är aktiv.'}</p>
  </section>;
}

const salesAccounts:Record<string,string>={'1580':'Kortfordringar','1680':'Andra kortfristiga fordringar','1510':'Kundfordringar','1930':'Företagskonto','3003':'Försäljning 6 %','2631':'Utgående moms 6 %'};
function SalesWorkspace({organizationId,reportId,sales,booking,manualUpload,busy,onBusy,onChanged}:{organizationId:string;reportId:string;sales?:SalesView|null;booking:number|null;manualUpload:boolean;busy:boolean;onBusy:(value:boolean)=>void;onChanged:()=>void}){
  const [open,setOpen]=useState(false);
  const [account,setAccount]=useState('');
  const [confirmed,setConfirmed]=useState(false);
  const [reason,setReason]=useState('');
  const [reopening,setReopening]=useState(false);
  const [error,setError]=useState('');
  const [saving,setSaving]=useState(false);
  const locked=busy||saving;
  const saved=sales?.approved;
  const ready=sales?.state==='ready';
  const rows:SalesLine[]=saved?.lines??(ready&&sales?.gross!=null&&sales.net!=null&&sales.vat!=null?[
    {account:account||'Motkonto',debit:sales.gross,credit:0},{account:'3003',debit:0,credit:sales.net},{account:'2631',debit:0,credit:sales.vat}
  ]:[]);
  async function submit(reopen:boolean){
    if(!sales||locked)return;
    setSaving(true);onBusy(true);setError('');
    try{
      const {token}=await checked(await fetch('/api/auth/csrf',{credentials:'include',cache:'no-store'}));
      const base='/api/agencies/organizations/'+encodeURIComponent(organizationId)+'/documents/reports/'+encodeURIComponent(reportId);
      await checked(await fetch(base+(reopen?'/sales-reopen':'/sales-posting'),{method:'POST',credentials:'include',headers:{'Content-Type':'application/json','X-Taxora-CSRF':token},body:JSON.stringify(reopen?{revision:sales.revision,reason}:{revision:sales.revision,sourceDocumentId:sales.sourceDocumentId,paymentAccount:account,confirmed,manualSourceConfirmed:manualUpload&&confirmed})}));
      setOpen(false);setReopening(false);setConfirmed(false);onChanged();
    }catch(e){setError(e instanceof Error?e.message:'Åtgärden misslyckades.');}
    finally{setSaving(false);onBusy(false);}
  }
  const status=sales?.state;
  return <section className="agency-sales-workspace" aria-label="Försäljningskontering">
    <div className="agency-sales-heading"><div><small>Försäljning exkl. moms</small><strong>{money(sales?.net??null,'kr')}</strong></div><div><small>Försäljningskontering</small><span className={'agency-period-status '+(status==='approved'||status==='empty'?'is-complete':status==='ready'||status==='stale'?'is-pending':'')}>{status==='approved'?(booking?'Bokförd · ver '+booking:'Godkänd'):status==='empty'?'Ingen försäljning':status==='ready'?'Förslag behöver granskas':status==='stale'?'Behöver granskas igen':sales?'Kan inte konteras':'Kontrolleras'}</span></div></div>
    <p>{sales?.message??'Kontrollerar försäljningsunderlaget …'}</p>
    {(ready||saved)&&<button className="agency-doc-main-action" type="button" aria-expanded={open} disabled={locked} onClick={()=>setOpen(v=>!v)}>{open?'Dölj konteringsförslag':saved?'Visa kontering':'Granska & kontera försäljning'}</button>}
    {open&&(ready||saved)&&<div className="agency-sales-editor">
      <h4>Sammanställning av kontering</h4><p>Verifierade appbetalningar. Bokförs som en verifikation per månad, daterad sista dagen i månaden. Bom ingår inte i appbetalningssumman.</p>
      {ready&&<label className="agency-sales-select">Motkonto (exempel)<select value={account} disabled={locked} onChange={e=>{setAccount(e.target.value);setConfirmed(false);}}><option value="">Välj efter avstämning</option>{['1580','1680','1510','1930'].map(a=><option key={a} value={a}>{a} – {salesAccounts[a]}</option>)}</select></label>}
      {saved&&status==='stale'&&<p role="alert">Visar tidigare godkända belopp. Återöppna för att skapa ett nytt förslag.</p>}
      <div className="agency-table-wrap"><table className="agency-sales-table"><thead><tr><th>Konto</th><th>Debet</th><th>Kredit</th></tr></thead><tbody>{rows.map((r,i)=><tr key={i}><td>{r.account}{salesAccounts[r.account]?' – '+salesAccounts[r.account]:''}</td><td>{r.debit?money(r.debit,'kr'):'–'}</td><td>{r.credit?money(r.credit,'kr'):'–'}</td></tr>)}<tr><th>Totalt</th><th>{money(rows.reduce((sum,r)=>sum+r.debit,0),'kr')}</th><th>{money(rows.reduce((sum,r)=>sum+r.credit,0),'kr')}</th></tr></tbody></table></div>
      {ready&&<><p>Kontrollera om beloppet är en fordran eller en faktisk inbetalning. Avgifter och utbetalningar hanteras separat.</p><label className="agency-inline-check"><input type="checkbox" checked={confirmed} disabled={locked} onChange={e=>setConfirmed(e.target.checked)}/> {manualUpload?'Jag har kontrollerat rapportens företagstillhörighet, fullständiga period, försäljning, moms, kontoplan och motkonto.':'Jag har kontrollerat försäljning, moms, kontoplan och motkonto mot underlagen.'}</label>
        <button className="agency-doc-main-action" type="button" disabled={locked||!account||!confirmed} onClick={()=>void submit(false)}>{saving?'Sparar …':'Godkänn och bokför'}</button></>}
      {saved&&!reopening&&<button className="portal-minor-action agency-small" type="button" disabled={locked} onClick={()=>setReopening(true)}>Återöppna kontering</button>}
      {saved&&reopening&&<div><p>Tidigare godkännande sparas i historiken.</p><label>Orsak<input className="agency-posting-input" maxLength={500} value={reason} disabled={locked} onChange={e=>setReason(e.target.value)}/></label><div className="agency-row-actions"><button className="agency-doc-main-action" type="button" disabled={locked||!reason.trim()} onClick={()=>void submit(true)}>Återöppna</button><button className="portal-minor-action agency-small" type="button" disabled={locked} onClick={()=>setReopening(false)}>Avbryt</button></div></div>}
      {error&&<p role="alert" className="portal-feedback portal-feedback-error">{error}</p>}
    </div>}
  </section>;
}
