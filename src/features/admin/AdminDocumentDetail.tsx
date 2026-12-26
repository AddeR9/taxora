import { useEffect,useState } from 'react';
import { AgencyOriginalPreview } from '@/features/agency-portal/AgencyOriginalPreview';
import { ManualPostingForm, type PostingCategory } from '@/features/documents/ManualPostingForm';
import type {PortalDocumentAssessment} from '@/features/documents/documentAssessmentView';
import {currentPortalAssessment,portalAssessmentLabels} from '@/features/documents/documentAssessmentView';
import '@/features/agency-portal/agency-portal.css';
import '@/features/admin/support-workbench.css';

const labels:Record<string,string>={analysis_failed:'AI-tolkning misslyckades',posting_failed:'Konteringsförslag misslyckades',processing:'Bearbetas',missing_period:'Period saknas',missing_hint:'Klassificering saknas',test_document:'Testunderlag',kind_mismatch:'Dokumenttyp ändrad',special_classification:'Klassificering kräver särskild bedömning',missing_lines:'Fakturarader saknas',allocation_required:'Företagarens fördelning saknas',loan_review:'Låneavi – särskild kontering',invalid_or_missing_vat:'Moms saknas eller är ogiltig',line_total_mismatch:'Fakturarader stämmer inte mot totalbeloppet',unknown_nature:'Okänd radtyp',invalid_line_amount:'Ogiltigt radbelopp',invalid_description:'Radbeskrivning saknas'};
export const diagnosticLabel=(code:string)=>labels[code]??code;
const placementLabels:Record<string,string>={not_placed:'Kunde inte placeras automatiskt',no_knowledge:'Taxora känner inte igen den här typen ännu',knowledge_ambiguous:'Flera möjliga placeringar',category_conflict:'AI:ns kostnadstyp skiljer sig från kunskapen',account_conflict:'AI:ns konto skiljer sig från kunskapen',vat_missing:'Moms saknas',vat_invalid:'Momsen är ogiltig',unexpected_vat:'Moms på en kostnad som inte ska ha moms',payment_not_established:'Betalsättet framgår inte',mixed_lines:'Blandade rader',allocation_present:'Företagaren har fördelat beloppet',unsupported_or_missing_currency:'Annan valuta än SEK',invalid_gross_amount:'Ogiltigt belopp',unsupported_document_kind:'Inte kvitto eller faktura',customer_rejected:'Kunden svarade att placeringen inte stämmer',agency_rejected:'Byrån svarade att placeringen inte stämmer',knowledge_revoked:'Den inlärda placeringen återkallades'};
export const placementLabel=(code:string)=>placementLabels[code]??diagnosticLabel(code);
const nature:Record<string,string>={expense:'Utgift',loan_principal:'Amortering',interest:'Ränta',fee:'Avgift',asset_installment:'Delbetalning tillgång',rounding:'Avrundning',unknown:'Okänd'};
type Hint={category:string;expenseAccount:string|null;ruleVersion:string;paymentEvidence:string;invoiceLines?:{lines:{description:string|null;amount:number|null;nature:string;subscription_suffix?:string|null}[];sum:number|null;issues:string[]};allocation?:{choices:{index:number;businessPercent:number}[];businessAmount:number;privateAmount:number}};
type Detail={id:string;organization:string;fileName:string;kind:string;status:string;period:string|null;documentDate:string|null;supplier:string|null;currency:string|null;grossAmount:number|null;vatAmount:number|null;analysisState:string;postingHintState:string|null;analysisModel:string|null;aiInputTokens:number|null;aiOutputTokens:number|null;hintInputTokens:number|null;hintOutputTokens:number|null;revision:string;portalAssessment?:PortalDocumentAssessment|null;hasPosting:boolean;hint:Hint|null;issues:string[];canRetry:boolean;canCorrect?:boolean;canPreview:boolean;work?:string;primaryIssue?:string;placementReasons?:string[]|null;canPost?:boolean;postingCategories?:PostingCategory[];learnEnabled?:boolean;agency?:string|null};
const number=(n:number|null|undefined)=>n==null?'Saknas':n.toLocaleString('sv-SE');
const money=(n:number|null|undefined)=>n==null?'Saknas':n.toLocaleString('sv-SE',{minimumFractionDigits:2,maximumFractionDigits:2});
export function AdminDocumentDetail({id,onBack,onCorrect}:{id:string;onBack:()=>void;onCorrect:()=>void}){
  const [detail,setDetail]=useState<Detail|null>(null);
  const [preview,setPreview]=useState(false);
  const [confirmed,setConfirmed]=useState(false);
  const [busy,setBusy]=useState(false);
  const [error,setError]=useState('');
  const [notice,setNotice]=useState('');
  const [refresh,setRefresh]=useState(0);
  const url='/api/admin/documents/'+encodeURIComponent(id);
  useEffect(()=>{
    const controller=new AbortController();
    setError('');setDetail(null);setConfirmed(false);
    fetch(url,{credentials:'include',cache:'no-store',signal:controller.signal})
      .then(async r=>{if(!r.ok)throw Error('Kunde inte hämta underlaget.');const data:Detail=await r.json();if(!controller.signal.aborted)setDetail(data);})
      .catch(e=>{if(!controller.signal.aborted)setError(e.message);});
    return ()=>controller.abort();
  },[url,refresh]);
  async function retry(){
    if(!detail?.canRetry||!confirmed||busy)return;
    setBusy(true);setError('');setNotice('');
    try{
      const csrf=await fetch('/api/auth/csrf',{credentials:'include',cache:'no-store'});
      if(!csrf.ok)throw Error('Sessionen behöver förnyas.');
      const {token}=await csrf.json();
      const r=await fetch(url+'/retry',{method:'POST',credentials:'include',cache:'no-store',headers:{'Content-Type':'application/json','X-Taxora-CSRF':token},body:JSON.stringify({revision:detail.revision,confirmed:true})});
      if(!r.ok)throw Error('Underlaget kunde inte köas. Uppdatera och försök igen.');
      const result=await r.json();setNotice(result.message);setRefresh(n=>n+1);
    }catch(e){setError(e instanceof Error?e.message:'Ett fel inträffade.');}
    finally{setBusy(false);}
  }
  const h=detail?.hint;
  const portal=currentPortalAssessment(detail?.portalAssessment,detail?.revision);
  const labels=portal?portalAssessmentLabels(portal):null;
  const route=detail?.work;
  const nextStep=route==='admin_action'?(detail?.canCorrect&&detail?.placementReasons?.length?'Kontrollera originalet, placera underlaget och lär Taxora.':detail?.canCorrect?'Kontrollera originalet och rätta de tolkade uppgifterna.':detail?.canRetry?'Kontrollera originalet. Du kan köra om klassificeringen om den är fel.':'Undersök originalet och analysresultatet. Eskalera till utveckling om felet inte kan rättas här.'):route==='owner_action'?'Företagaren behöver komplettera. Ändra inte företagarens val.':route==='special_review'?(detail?.canPost?'Kräver bokföringsbedömning. Kontera manuellt nedan.':'Kräver separat bokföringsbedömning. Ingen automatisk kontering eller adminrättning.'):route==='processing'?'Analys pågår. Uppdatera detaljer när den är klar.':route==='agency'?'Hanteras normalt av '+(detail?.agency??'kundens redovisningsbyrå')+'. Du kan kontera här om byrån behöver hjälp.':'Ingen identifierad adminåtgärd.';
  const routeLabel=route==='admin_action'?'Behöver åtgärdas':route==='owner_action'?'Inväntar företagare':route==='special_review'?'Särskild bedömning':route==='processing'?'Bearbetas':route==='agency'?'Hos redovisningsbyrå':'Ingen identifierad åtgärd';
  return <section className="support-workbench">
    <div className="support-controls support-navigation"><button type="button" onClick={onBack} disabled={busy}>Tillbaka till underlag</button><button type="button" disabled={busy} onClick={()=>setRefresh(n=>n+1)}>Uppdatera detaljer</button></div>
    {error&&<p role="alert" className="taxora-admin-error">{error}</p>}
    {notice&&<p role="status">{notice}</p>}
    {!detail&&!error&&<p role="status">Hämtar underlaget…</p>}
    {detail&&<>
      <section className="support-card"><h2>{detail.supplier||detail.fileName}</h2><p>{detail.organization} · {detail.fileName} · {detail.period?.slice(0,7)??'Okänd period'}</p><div className="taxora-admin-case-next"><strong>{routeLabel}</strong>{detail.issues.length>0&&<p>{placementLabel(detail.primaryIssue??detail.issues[0])}</p>}{!!detail.placementReasons?.length&&<p>Varför: {detail.placementReasons.map(placementLabel).join(' · ')}</p>}<p>{nextStep}</p>{detail.canPost&&route!=='special_review'&&<p>Du kan också kontera underlaget direkt under "Kontera och gör klart" längre ner.</p>}
          {detail.canCorrect&&route==='admin_action'&&<button type="button" className="support-primary" disabled={busy} onClick={onCorrect}>{detail.placementReasons?.length?'Placera och lär Taxora':'Korrigera tolkningen'}</button>}
          {detail.canRetry&&route==='admin_action'&&<div className="taxora-admin-retry"><label className="support-check"><input type="checkbox" checked={confirmed} disabled={busy} onChange={e=>setConfirmed(e.target.checked)}/> Kör ny AI-klassificering och fakturaradsanalys (nytt AI-anrop).</label><button type="button" disabled={!confirmed||busy} onClick={()=>void retry()}>Tolka om klassificering</button><small>Original och metadata bevaras. Sparade fördelningar och granskade underlag skyddas.</small></div>}
        </div>
        <details><summary>Visa diagnostik ({detail.issues.length})</summary>
          {detail.issues.length?<ul>{detail.issues.map(code=><li key={code}>{placementLabel(code)}</li>)}</ul>:<p>Inga diagnostiska varningar. Detta innebär inte att underlaget är godkänt.</p>}
          <p>Dokument: {detail.status} · AI: {detail.analysisState} · Klassificering: {detail.postingHintState??'Saknas'} · Kontering: {detail.hasPosting?'Finns':'Saknas'}</p><small>{detail.id}</small>
        </details>
      </section>
      <div className="support-compare"><section className="support-card support-preview"><h3>Original</h3>{detail.canPreview?(preview?<AgencyOriginalPreview url={url+'/original'} fileName={detail.fileName}/>:<button type="button" onClick={()=>setPreview(true)}>Visa original</button>):<p>Filformatet kan inte förhandsvisas här.</p>}</section>
      <section className="support-card"><h3>Tolkade uppgifter</h3><dl><dt>Dokumenttyp</dt><dd>{detail.kind}</dd><dt>Datum</dt><dd>{detail.documentDate??'Saknas'}</dd><dt>Belopp ({detail.currency??'okänd valuta'})</dt><dd>{money(detail.grossAmount)}</dd><dt>Moms</dt><dd>{money(detail.vatAmount)}</dd><dt>Kostnadstyp</dt><dd>{labels?.category??'Bedömning saknas'}</dd><dt>Klassificering</dt><dd>{labels?.classification??'Bedömning saknas'}</dd><dt>Granskningsstatus</dt><dd>{labels?.review??'Bedömning saknas'}</dd><dt>Föreslaget kostnadskonto</dt><dd>{portal?.assessment.accountHint??'Saknas'}</dd><dt>Föreslaget förfallodatum</dt><dd>{portal?.dates.dueDate??'Saknas'}</dd><dt>Föreslagen tjänsteperiod</dt><dd>{portal?.dates.servicePeriodStart&&portal.dates.servicePeriodEnd?portal.dates.servicePeriodStart+' – '+portal.dates.servicePeriodEnd:'Saknas'}</dd><dt>Betalningsindikation</dt><dd>{h?.paymentEvidence??'Saknas'}</dd><dt>Regelversion</dt><dd>{h?.ruleVersion??'Saknas'}</dd></dl></section></div>
      {detail.canPost&&<ManualPostingForm key={detail.revision} endpoint={url+'/manual-posting'} learnMode={detail.learnEnabled?'save':null} source={{id:detail.id,revision:detail.revision,kind:detail.kind,supplier:detail.supplier,documentDate:detail.documentDate,period:detail.period,grossAmount:detail.grossAmount,vatAmount:detail.vatAmount,category:h?.category,lines:h?.invoiceLines?.lines}} categories={detail.postingCategories??[]} onDone={message=>{setNotice(message);setRefresh(n=>n+1);}}/>}
      <section className="support-card"><h3>Fakturarader</h3>{h?.invoiceLines?<><div className="taxora-admin-scroll"><table><thead><tr><th>Rad</th><th>Typ</th><th>Belopp</th><th>Företagsandel</th></tr></thead><tbody>{h.invoiceLines.lines.map((l,i)=><tr key={i}><td>{l.description??'Saknas'}{l.subscription_suffix?' · …'+l.subscription_suffix:''}</td><td>{nature[l.nature]??l.nature}</td><td>{money(l.amount)}</td><td>{h.allocation?.choices.find(c=>c.index===i)?.businessPercent??'–'}{h.allocation?.choices.some(c=>c.index===i)?' %':''}</td></tr>)}</tbody></table></div><p>Radsumma: {money(h.invoiceLines.sum)}</p>{h.allocation&&<p>Sparad bruttofördelning: företag {money(h.allocation.businessAmount)} · privat {money(h.allocation.privateAmount)}</p>}</>:<p>Ingen sparad fakturaradsanalys.</p>}</section>
      <section className="support-card"><details><summary>Tekniska detaljer och AI-statistik</summary><p>Modell: {detail.analysisModel??'Saknas'}</p><p>Dokumenttolkning: {number(detail.aiInputTokens)} input · {number(detail.aiOutputTokens)} output tokens</p><p>Separat klassificering: {number(detail.hintInputTokens)} input · {number(detail.hintOutputTokens)} output tokens</p><details><summary>Visa sparat analysresultat (JSON)</summary><pre style={{whiteSpace:'pre-wrap',overflowWrap:'anywhere'}}>{JSON.stringify(h,null,2)}</pre></details></details></section>
    </>}
  </section>;
}
