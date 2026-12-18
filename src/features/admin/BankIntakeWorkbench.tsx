import { useEffect,useState } from 'react';
import './bank-intake-workbench.css';
import { BankSourceIcon } from '@/shared/ui/BankSourceIcon';
import { bankFromInstitute } from '@/shared/ui/bankIdentity';
import { intakeRequest } from '@/features/bank/bankIntakeApi';
type Mapping={date:number;description:number;amount:number;balance:number|null;dateFormat:string;decimalMark:string;source:number|null;account:number|null;currency:number|null;debit?:number|null;credit?:number|null;debitNegative?:boolean;invertAmount?:boolean;sourceRanges?:number[][]|null};
type Entry={id:string;fileName:string;organization:string;createdAt:string};
type Detail={selectedInstitute?:string|null;dateFormats:string[];layouts?:{signature:string;layout:string;headers:string[];rowCount:number}[];raw?:{encoding:string;lines:string[];truncated:boolean}|null;id:string;fileName:string;revision:string;headers:string[]|null;signature:string|null;error:string|null;bankHint?:string|null;learnedInstitute?:string|null;institutes:string[];version:number;approved:boolean;aiEnabled:boolean;assistantEnabled?:boolean;zeroShotEnabled?:boolean;blindTestEnabled?:boolean;proposal:Mapping|null;accounts:{id:string;label:string;kind:string}[]};
type Preview={start:string;end:string;count:number;debit:number;credit:number;previewHash:string;canBind:boolean;caseSpecific?:boolean;version?:number|null;excludedRows?:number;sample:{bookingDate:string;description:string;amount:number}[]};
type DocumentLocation={source:number|null;row:number|null;column:number|null;page:number|null};
type DocumentReport={documentType:string;ambiguous:boolean;classificationLocation:DocumentLocation|null;facts:{field:string;value:string;location:DocumentLocation|null;evidenceStatus:string}[]};
type DocumentIdentity={documentType:string;name:string|null;certainty:'observed'|'inferred'|'unknown';evidence:string;suggestedInstitute:string|null;registryMatch:boolean};
type Diagnostics={model:string;returnedModel?:string|null;requests:number;inputTokens:number;outputTokens:number;reasoningTokens:number;hostedToolCalls?:number;elapsedMs:number;incompleteReason?:string|null;providerErrorCode?:string|null;providerErrorParam?:string|null};
type UnderstandingResult={identity:DocumentIdentity|null;document:DocumentReport|null;answer:string;status:string;attempts:{tool:string;result:string}[];diagnostics?:Diagnostics|null;continuation?:string|null};
type AgentResult={proposal:Mapping|null;signature:string|null;headers?:string[]|null;answer:string;status:string;attempts:{tool:string;result:string}[];calls:number;continuation?:string|null;document?:DocumentReport|null;transactions?:{count:number;start:string|null;end:string|null;balanceChecked:boolean;currencyChecked:boolean}|null};
const documentKinds:Record<string,string>={bank_statement:'Kontoutdrag',invoice:'Faktura',receipt:'Kvitto',credit_note:'Kreditnota',income_report:'Intäktsrapport',payment_notice:'Betalningsunderlag',loan_statement:'Lånebesked',other:'Övrigt underlag',unknown:'Oklart dokument'};
const documentFields:Record<string,string>={issuer:'Avsändare',document_date:'Dokumentdatum',due_date:'Förfallodatum',period_start:'Period från',period_end:'Period till',currency:'Valuta',total_amount:'Totalbelopp',vat_amount:'Moms',opening_balance:'Ingående saldo',closing_balance:'Utgående saldo'};
const locationLabel=(l:DocumentLocation|null)=>l?.source!=null&&l.row!=null&&l.column!=null?
  'Källa '+(l.source+1)+' · rad '+(l.row+1)+' · kolumn '+(l.column+1):
  l?.page!=null?'Sida '+l.page:'';
type DocumentTestResult={document:DocumentReport|null;status:string;field?:string|null;identity?:DocumentIdentity|null;answer?:string;diagnostics?:Diagnostics|null;attempts?:{tool:string;result:string}[]};
function IdentityFacts({identity}:{identity:DocumentIdentity}){
  return <div className="bi-document-report"><h3>{identity.name??documentKinds[identity.documentType]??'Dokument'} <small>{identity.certainty==='observed'?'AI-avläst':identity.certainty==='inferred'?'AI:s bedömning':'Avsändare ej fastställd'}</small></h3>
    <p>{identity.evidence}</p>{identity.registryMatch&&<small>AI har slagit upp institutet i clearingregistret. Kontot är inte verifierat.</small>}</div>;
}
function ModelInfo({diagnostics}:{diagnostics:Diagnostics}){
  return <details><summary>Analysinformation · {diagnostics.returnedModel||diagnostics.model}</summary>
    <small>{diagnostics.requests} API-anrop{diagnostics.hostedToolCalls?' · '+diagnostics.hostedToolCalls+' kodkörningar':''} · {diagnostics.inputTokens} input / {diagnostics.outputTokens} output-tokens · {diagnostics.reasoningTokens} resonemangstokens · {(diagnostics.elapsedMs/1000).toFixed(1)} s {diagnostics.incompleteReason?' · '+diagnostics.incompleteReason:''}{diagnostics.providerErrorCode?' · Leverantör: '+diagnostics.providerErrorCode:''}{diagnostics.providerErrorParam?' ('+diagnostics.providerErrorParam+')':''}</small></details>;
}
function DocumentFacts({report}:{report:DocumentReport}){
  return <><small>Preliminära uppgifter. En källträff är inte en bokföringskontroll.</small>{report.facts.length>0&&<dl>{report.facts.map(f=><div key={f.field}><dt>{documentFields[f.field]??f.field}</dt><dd>{f.value} <small>{f.evidenceStatus==='source_matched'?'Källträff':'AI-avläst'}{locationLabel(f.location)?' · '+locationLabel(f.location):''}</small></dd></div>)}</dl>}</>;
}
type AgentTurn={question:string;result:AgentResult};
type Format={instituteHint?:string|null;signature:string;version:number;enabled:boolean;createdAt:string};
const base='/api/admin/bank-intake';
const initialInstruction='Undersök originalet, identifiera dokumenttyp, extrahera synliga uppgifter och testa en säker tolkning.';
const canValidate=(mapping:Mapping)=>mapping.date>=0&&mapping.description>=0&&(mapping.amount>=0||(mapping.debit!=null&&mapping.credit!=null));
const empty:Mapping={date:-1,description:-1,amount:-1,balance:null,dateFormat:'yyyy-MM-dd',decimalMark:',',source:null,account:null,currency:null};
export function BankIntakeWorkbench(){
  const [items,setItems]=useState<Entry[]>([]);const [total,setTotal]=useState(0);
  const [blindTest,setBlindTest]=useState(false);const [aiFirst,setAiFirst]=useState(false);const [assistantEnabled,setAssistantEnabled]=useState(false);
  const [continuation,setContinuation]=useState<string|null>(null);
  const [dialogContext,setDialogContext]=useState<string|null>(null);
  const [understandingTurns,setUnderstandingTurns]=useState<{question:string;result:UnderstandingResult}[]>([]);
  const [identity,setIdentity]=useState<DocumentIdentity|null>(null);
  const [manualInstitute,setManualInstitute]=useState(false);
  const [testQuestion,setTestQuestion]=useState('');
  const [queueLoaded,setQueueLoaded]=useState(false);const [queueError,setQueueError]=useState('');const [formatError,setFormatError]=useState('');
  const [formats,setFormats]=useState<Format[]>([]);
  const [detail,setDetail]=useState<Detail|null>(null);const [map,setMap]=useState<Mapping>(empty);
  const [institute,setInstitute]=useState('');
  const [account,setAccount]=useState('');const [reason,setReason]=useState('');const [confirmed,setConfirmed]=useState(false);
  const [formatConfirmed,setFormatConfirmed]=useState(false);
  const [preview,setPreview]=useState<Preview|null>(null);const [bindAccount,setBindAccount]=useState(false);
  const [turns,setTurns]=useState<AgentTurn[]>([]);const [question,setQuestion]=useState('');
  const [analysis,setAnalysis]=useState<'idle'|'ai'|'fallback'|'approved'|'manual'|'unreadable'>('idle');
  const [busy,setBusy]=useState(false);const [error,setError]=useState('');const [message,setMessage]=useState('');
  const [view,setView]=useState<'queue'|'formats'|'test'>('queue');
  const [testFile,setTestFile]=useState<File|null>(null);
  const [testResult,setTestResult]=useState<DocumentTestResult|null>(null);
  const reload=async()=>{
    await Promise.all([
      intakeRequest<{items:Entry[];total:number;blindTestEnabled?:boolean;aiFirstEnabled?:boolean;assistantEnabled?:boolean}>(base).then(queue=>{setAssistantEnabled(Boolean(queue.assistantEnabled));setBlindTest(Boolean(queue.blindTestEnabled));setAiFirst(Boolean(queue.aiFirstEnabled));setItems(queue.items);setTotal(queue.total);setQueueLoaded(true);setQueueError('');}).catch(()=>{setQueueLoaded(false);setQueueError('Importkön kunde inte hämtas. Försök igen.');}),
      intakeRequest<Format[]>('/api/admin/bank-formats').then(registry=>{setFormats(registry);setFormatError('');}).catch(()=>setFormatError('Mallhistoriken kunde inte hämtas. Försök igen.'))
    ]);
  };
  useEffect(()=>{void reload().catch(e=>setError(e.message));},[]);
  const action=async(fn:()=>Promise<void>)=>{if(busy)return;setBusy(true);setError('');setMessage('');try{await fn();}catch(e){setError(e instanceof Error?e.message:'Åtgärden misslyckades.');}finally{setBusy(false);}};
  const loadDetail=async(id:string,signature?:string,selectedInstitute?:string)=>{
    const params=new URLSearchParams();if(signature)params.set('signature',signature);if(selectedInstitute!==undefined)params.set('institute',selectedInstitute);
    const row=await intakeRequest<Detail>(base+'/'+id+(params.size?'?'+params.toString():''));
    setAnalysis(row.zeroShotEnabled&&!signature?'idle':row.approved?'approved':row.proposal?'fallback':row.headers?'manual':'unreadable');
    setDetail(row);setMap(row.zeroShotEnabled&&!signature?empty:row.proposal??empty);setInstitute(row.selectedInstitute??'');
    setPreview(null);setConfirmed(false);setFormatConfirmed(false);setBindAccount(false);setReason('');setAccount('');
    if(row.approved&&row.proposal&&row.signature&&!row.zeroShotEnabled){
      try{setPreview(await intakeRequest<Preview>(base+'/'+row.id+'/preview','POST',{revision:row.revision,mapping:row.proposal,signature:row.signature}));}
      catch{setMessage('Den godkända mallen kunde inte validera detta underlag. Kontrollera avvikelsen.');}
    }
    return row;
  };
  const previewMapping=async(row:Detail,mapping:Mapping)=>{
    setPreview(null);setConfirmed(false);setFormatConfirmed(false);setBindAccount(false);
    if(!row.signature||!canValidate(mapping))return;
    const result=await intakeRequest<Preview>(base+'/'+row.id+'/preview','POST',{revision:row.revision,mapping,signature:row.signature,instituteHint:row.selectedInstitute??null});
    setPreview(result);
    if(result.version!=null)setDetail(old=>old?.id===row.id&&old.signature===row.signature?{...old,version:result.version!}:old);
  };
  const propose=async(row:Detail,instruction:string,current:Mapping|null=null,context:string|null=null)=>{
    let selected=row;let mapping=row.zeroShotEnabled?null:current??row.proposal;
    const result=await intakeRequest<AgentResult>(base+'/'+row.id+'/analyze','POST',{revision:row.revision,question:instruction,signature:row.zeroShotEnabled?null:row.signature,mapping:row.zeroShotEnabled?null:current??row.proposal,history:!row.zeroShotEnabled&&current?turns.slice(-3).map(t=>({question:t.question,answer:t.result.answer})):[],continuation:row.zeroShotEnabled?context:null});
    setContinuation(result.continuation??null);
    setTurns(old=>[...old,{question:instruction,result}].slice(-8));
    if(result.proposal&&result.signature){
      if(result.proposal.sourceRanges&&result.headers){
        // The AI's original-bound plan is not a legacy table candidate. Keep
        // its coordinates in the reviewed mapping and replay it on the server.
        selected={...row,signature:result.signature,headers:result.headers,layouts:[],error:null,version:0,approved:false,proposal:null};
        setDetail(selected);
      }else if(result.signature!==row.signature)selected=await loadDetail(row.id,result.signature,row.selectedInstitute??undefined);
      mapping=result.proposal;setMap(mapping);setAnalysis('ai');
    }else{
      setAnalysis(row.zeroShotEnabled?'idle':mapping?'fallback':row.headers?'manual':'unreadable');
      setMap(mapping??empty);
      if(row.zeroShotEnabled){setDetail({...row,headers:null,signature:null,proposal:null,approved:false,version:0});setPreview(null);setConfirmed(false);setFormatConfirmed(false);setBindAccount(false);}
    }
    if(mapping)await previewMapping(selected,mapping);
  };
  const understand=async(row:Detail,instruction:string,context:string|null,initial=false)=>{
    const result=await intakeRequest<UnderstandingResult>(base+'/'+row.id+'/understand','POST',{revision:row.revision,question:instruction,continuation:context});
    setDialogContext(result.continuation??null);
    setUnderstandingTurns(old=>[...old,{question:instruction,result}].slice(-8));
    let selected=row;
    if(result.identity){
      setIdentity(result.identity);
      if(result.identity.documentType!=='bank_statement'){setPreview(null);setConfirmed(false);setBindAccount(false);setMap(empty);selected={...row,headers:null,signature:null,proposal:null};setDetail(selected);}
      // The AI's suggestion is preliminary and does not approve any account or
      // write a bank format. A manual correction takes precedence.
      if(initial||!manualInstitute){
        const suggested=result.identity.suggestedInstitute;
        selected={...selected,selectedInstitute:suggested??null};
        setInstitute(suggested??'');setDetail(selected);
        if(!initial&&suggested!==(row.selectedInstitute??null)){setPreview(null);setConfirmed(false);setBindAccount(false);}
      }
    }
    // Show understanding as soon as it arrives, before the independent import
    // request. Actual imports still require original-bound preview and approval.
    if(initial&&result.status==='completed'&&result.identity?.documentType==='bank_statement'&&row.aiEnabled){
      await propose(selected,'Förbered en verifierbar transaktionstolkning av originalet för granskning. Gör ingen import.');
    }
  };
  const prepareImport=()=>void action(async()=>{
    if(detail)await propose(detail,'Förbered eller korrigera den verifierbara transaktionstolkningen. Gör ingen import.',map,continuation);
  });
  const open=(id:string,signature?:string)=>void action(async()=>{
    setTurns([]);setQuestion('');setContinuation(null);setUnderstandingTurns([]);setDialogContext(null);setIdentity(null);setManualInstitute(false);
    const row=await loadDetail(id,signature);
    if(row.assistantEnabled&&!signature){await understand(row,'Undersök originalet förutsättningslöst. Vad är det, vem har utfärdat det och vilka ledtrådar hittar du?',null,true);return;}
    if(!signature&&row.aiEnabled&&(row.zeroShotEnabled||!row.approved))await propose(row,row.zeroShotEnabled?
      initialInstruction:
      'Undersök underlaget, sök tidigare kunskap och testa en säker tolkning.');
    else if(!row.zeroShotEnabled&&!row.approved&&row.proposal)await previewMapping(row,row.proposal);
  });
  const edit=(change:Partial<Mapping>)=>{setMap(old=>({...old,...change}));setAnalysis('manual');setFormatConfirmed(false);setPreview(null);setConfirmed(false);setBindAccount(false);};
  const restart=()=>void action(async()=>{
    if(!detail?.zeroShotEnabled)return;
    setTurns([]);setQuestion('');setContinuation(null);setUnderstandingTurns([]);setDialogContext(null);setIdentity(null);setManualInstitute(false);setMap(empty);setPreview(null);setAnalysis('manual');
    setConfirmed(false);setFormatConfirmed(false);setBindAccount(false);
    const row=await loadDetail(detail.id);
    if(row.assistantEnabled)await understand(row,'Undersök originalet från början. Vad är det och vem har utfärdat det?',null,true);else await propose(row,initialInstruction);
  });
  const sendInstruction=()=>void action(async()=>{
    if(!detail||!question.trim())return;
    const instruction=question.trim();setQuestion('');
    if(detail.assistantEnabled)await understand(detail,instruction,dialogContext);else await propose(detail,instruction,map,continuation);
  });
  const validate=()=>void action(async()=>{if(detail)await previewMapping(detail,map);});
  const replayPending=async()=>{
    const result=await intakeRequest<{imported:number;conflicts:number;checkedCount:number}>(base+'/replay','POST',{});
    await reload();return result;
  };
  const replay=()=>void action(async()=>{const r=await replayPending();setMessage(`${r.checkedCount} underlag kontrollerade, ${r.imported} importerade automatiskt, ${r.conflicts} samtidiga konflikter.`);});
  const learn=()=>void action(async()=>{if(!detail||!preview||!formatConfirmed)return;
    const result=await intakeRequest<{version:number;message:string}>(base+'/'+detail.id+'/learn','POST',{revision:detail.revision,mapping:map,accountId:'00000000-0000-0000-0000-000000000000',expectedVersion:detail.version,previewHash:preview.previewHash,confirmed:true,instituteHint:institute||null,signature:detail.signature});
    setDetail({...detail,version:result.version,approved:true,proposal:map,learnedInstitute:institute||null});setAnalysis('approved');setMessage(result.message);setFormatConfirmed(false);await reload();
    try{const r=await replayPending();if(r.imported){setDetail(null);setPreview(null);setMessage(result.message+' '+r.imported+' väntande underlag importerades automatiskt.');}}catch{setMessage(result.message+' Återbearbetningen kunde inte slutföras. Använd Kontrollera väntande underlag igen.');}
  });
  const resolve=()=>void action(async()=>{if(!detail||!preview||!confirmed||!account||!reason.trim())return;
    const result=await intakeRequest<{message:string}>(base+'/'+detail.id+'/resolve','POST',{revision:detail.revision,mapping:map,accountId:account,
      expectedVersion:detail.version,previewHash:preview.previewHash,reason:reason.trim(),confirmed,bindAccount,instituteHint:institute||null,signature:detail.signature});
    setDetail(null);setPreview(null);setMessage(result.message);await reload();
    if(!detail.zeroShotEnabled)try{const r=await replayPending();if(r.imported)setMessage(result.message+' '+r.imported+' ytterligare underlag importerades automatiskt.');}catch{setMessage(result.message+' Återbearbetningen kunde inte slutföras.');}
  });
  const revise=(f:Format,restoreVersion:number|null)=>void action(async()=>{
    const current=formats.filter(x=>x.signature===f.signature).reduce((max,x)=>Math.max(max,x.version),0);
    await intakeRequest('/api/admin/bank-formats/'+f.signature+'/revision','POST',{expectedVersion:current,restoreVersion});await reload();
    setMessage(restoreVersion===null?'Importmallen har pausats.':'En ny version med tidigare godkänd mappning har sparats.');
  });
  const runDocumentTest=()=>void action(async()=>{
    if(!testFile)return;
    setTestResult(null);
    const form=new FormData();form.append('file',testFile);if(assistantEnabled)form.append('question',testQuestion);
    setTestResult(await intakeRequest<DocumentTestResult>(base+'/document-test','POST',form));
  });
  const unchangedApproved=Boolean(detail?.approved&&detail.proposal&&JSON.stringify(detail.proposal)===JSON.stringify(map));
  const money=(n:number)=>n.toLocaleString('sv-SE',{style:'currency',currency:'SEK'});
  return <section className="taxora-admin-panel">
    <div className="taxora-admin-work-filters">
      <button type="button" aria-pressed={view==='queue'} disabled={busy} onClick={()=>{setView('queue');setTestFile(null);setTestResult(null);setDetail(null);setError('');setMessage('');}}>Underlag att kontrollera ({queueLoaded?total:'–'})</button>
      <button type="button" aria-pressed={view==='formats'} disabled={busy} onClick={()=>{setView('formats');setTestFile(null);setTestResult(null);setDetail(null);setError('');setMessage('');}}>Gemensam bankkunskap</button>
      {blindTest&&<button type="button" aria-pressed={view==='test'} disabled={busy} onClick={()=>{setView('test');setDetail(null);setError('');setMessage('');}}>Testa dokument</button>}
    </div>
    {(queueError||formatError)&&<div role="alert"><p>{queueError||formatError}</p><button type="button" disabled={busy} onClick={()=>void action(reload)}>Försök igen</button></div>}
    {error&&<p role="alert" className="taxora-admin-error">{error}</p>}
    {message&&<p role="status">{message}</p>}
    {busy&&<p role="status">Bearbetar …</p>}
    {view==='test'&&blindTest?<section className="bi-agent">
      <h3>Testa ett okänt dokument</h3>
      <p>Originalet skickas till AI-leverantören för preliminär dokumenttolkning. Taxora sparar inte testet eller lär sig en mall av det.</p>
      <form onSubmit={e=>{e.preventDefault();runDocumentTest();}}>
        <label htmlFor="bi-test-file">Välj original (max 5 MiB)</label>
        <input id="bi-test-file" type="file" accept=".pdf,.jpg,.jpeg,.png,.webp,.xls,.xlsx,.csv,.tsv,.txt,.docx" disabled={busy} onChange={e=>{setTestFile(e.target.files?.[0]??null);setTestResult(null);}}/>
        {testFile&&testFile.size>5*1024*1024&&<small role="alert">Filen är större än 5 MiB.</small>}
        {assistantEnabled&&<><label htmlFor="bi-test-question">Fråga till AI (valfritt)</label><textarea id="bi-test-question" maxLength={1000} value={testQuestion} onChange={e=>setTestQuestion(e.target.value)} disabled={busy} placeholder="Vad är detta för dokument?"/></>}
        <button type="submit" className="bi-primary" disabled={busy||!testFile||testFile.size>5*1024*1024}>Analysera dokument</button>
      </form>
      {testResult&&<div className="bi-document-report" aria-live="polite">
        {testResult.identity&&<IdentityFacts identity={testResult.identity}/>}
        {testResult.answer&&<p>{testResult.answer}</p>}{testResult.diagnostics&&<ModelInfo diagnostics={testResult.diagnostics}/>}
        {testResult.document?<><h3>{documentKinds[testResult.document.documentType]??'Oklart dokument'}{testResult.document.ambiguous?' · behöver granskas':''}</h3><DocumentFacts report={testResult.document}/></>:(!testResult.identity&&<p>Ingen dokumenttolkning kunde slutföras. Status: {testResult.status}{testResult.field?' · '+testResult.field:''}</p>)}
      </div>}
    </section>:view==='formats'?<div className="taxora-admin-document-list">
      {!formatError&&!formats.length&&<p>Inga godkända mallar ännu.</p>}
      {[...formats].sort((a,b)=>(a.instituteHint||'').localeCompare(b.instituteHint||'','sv')||a.signature.localeCompare(b.signature)||b.version-a.version).map(f=>{const latest=Math.max(...formats.filter(x=>x.signature===f.signature).map(x=>x.version));
        return <article key={f.signature+f.version} className="taxora-admin-action-row"><span>{f.instituteHint&&<BankSourceIcon bank={bankFromInstitute(f.instituteHint)}/>}<strong>{f.instituteHint||"Format"} {f.signature.slice(0,12)} · v{f.version}</strong><small>{f.version===latest?(f.enabled?'Aktiv':'Pausad'):'Historik'}</small></span>
          {!blindTest&&f.enabled&&<button type="button" disabled={busy} onClick={()=>revise(f,f.version===latest?null:f.version)}>{f.version===latest?'Pausa':'Återställ som ny version'}</button>}</article>;})}
    </div>:detail?<div className="bi-review">
      <div className="bi-toolbar"><button type="button" disabled={busy} onClick={()=>{setDetail(null);setPreview(null);setError('');setMessage('');}}>‹ Tillbaka</button><a href={base+'/'+detail.id+'/original'} download>Originalfil ↓</a></div>
      <header className="bi-heading">
        <div className="bi-bank"><BankSourceIcon bank={bankFromInstitute(institute||detail.bankHint||'')}/><div><h2>{institute||identity?.name||detail.bankHint||'Dokument'}</h2><small>{detail.fileName}{identity?.name&&!manualInstitute?' · AI:s preliminära identifiering':''}</small></div></div>
        <span className={'bi-state '+(preview?'bi-ok':'')}>{busy?'Analyserar…':preview?'Validerat underlag':detail.headers?'Tolkning föreslagen':detail.zeroShotEnabled?'Dokumentanalys':'Behöver kontroll'}</span>
      </header>
      <div className="bi-metrics">
        <div><small>Transaktioner i filen</small><strong>{preview?.count??detail.layouts?.find(l=>l.signature===detail.signature)?.rowCount??'–'}</strong></div>
        <div><small>Validering</small><strong>{preview?'Godkänd':'Ej klar'}</strong></div>
        <div><small>Gemensam bankkunskap</small><strong>{detail.blindTestEnabled?'Pausad':detail.zeroShotEnabled?'Används inte av AI':unchangedApproved?'Godkänt format':'Nytt format'}</strong></div>
      </div>
      <div className="bi-analysis" role="status"><strong>{busy?'Bearbetar underlaget':analysis==='ai'?'AI-tolkning':analysis==='approved'?'Godkänd bankmall':analysis==='fallback'?'Automatiskt formatförslag':analysis==='manual'?'Manuell tolkning':'Formatet behöver granskas'}</strong>
      <p>{busy?'Taxora analyserar och kontrollerar filen.':analysis==='fallback'?'AI gav inget validerat förslag. Taxora använder den identifierade kolumnstrukturen.':analysis==='ai'?'AI har föreslagit en tolkning av originalet.':analysis==='approved'?'Tidigare godkänd kunskap återanvänds.':analysis==='unreadable'?'Ingen säker filstruktur hittades. Originalet ligger kvar.':detail.zeroShotEnabled&&!detail.headers?'Se AI:s dokumenttolkning nedan. En import kräver att transaktionerna kan verifieras mot originalet.':'Kontrollera tolkningen innan import.'}{!busy&&preview?' Samtliga föreslagna transaktionsrader har kontrollerats.':''}</p>
      </div>
      {(detail.aiEnabled||detail.assistantEnabled)&&<section className="bi-agent">
        <div className="bi-toolbar"><h3>Taxora AI · Analysassistent</h3>{detail.zeroShotEnabled&&<button type="button" disabled={busy} onClick={restart}>Ny blindanalys</button>}</div>
        <p>{detail.blindTestEnabled?'Blindtest: AI läser originalet utan gemensam bankkunskap. Import och inlärning är pausade.':detail.zeroShotEnabled?'AI läser originalet utan gemensam bankkunskap. Ställ följdfrågor eller starta en ny blindanalys.':'Be AI undersöka filen, testa en annan tolkning eller förklara ett valideringsfel. Inga ändringar sparas utan ditt godkännande.'}</p>
        <div className="bi-agent-thread" aria-live="polite">
          {understandingTurns.map((turn,i)=><div className="bi-agent-turn" key={'understanding-'+i}>
            <div className="bi-agent-question">{turn.question}</div>
            <div className="bi-agent-answer"><strong>Taxora AI</strong>
              {turn.result.identity&&<IdentityFacts identity={turn.result.identity}/>}
              {turn.result.document&&<DocumentFacts report={turn.result.document}/>}
              <p>{turn.result.answer||'Ingen färdig förklaring från modellen.'}</p>
              {turn.result.status!=='completed'&&<small>Analysstatus: {turn.result.status}</small>}
              {turn.result.diagnostics&&<ModelInfo diagnostics={turn.result.diagnostics}/>}
              {turn.result.attempts.length>0&&<details><summary>Utförda verktyg ({turn.result.attempts.length})</summary><ul>{turn.result.attempts.map((a,j)=><li key={j}>{a.tool}: {a.result}</li>)}</ul></details>}
            </div>
          </div>)}
          {turns.map((turn,i)=><div className="bi-agent-turn" key={i}>
            <div className="bi-agent-question">{turn.question}</div>
            <div className="bi-agent-answer">
              <strong>{detail.assistantEnabled?'Separat importanalys':'Taxora AI'}</strong>
              {turn.result.attempts.length>0&&<details><summary>Utförda verktyg ({turn.result.attempts.length})</summary><ul>{turn.result.attempts.map((a,j)=><li key={j}>{a.tool}: {a.result}</li>)}</ul></details>}
              {turn.result.document&&<details className="bi-document-report" open>
                <summary>Dokumenttolkning · {documentKinds[turn.result.document.documentType]??'Oklart dokument'}{turn.result.document.ambiguous?' · behöver granskas':''}</summary>
                <DocumentFacts report={turn.result.document}/>
                {turn.result.transactions&&<p>{turn.result.transactions.count} transaktioner validerade mot originalets rader.</p>}
              </details>}
              <p>{turn.result.answer||'Ingen färdig förklaring från modellen.'}</p>
              <small>{turn.result.proposal?'AI har verifierat en preliminär transaktionstolkning.':'Ingen verifierad transaktionstolkning i detta försök.'} {turn.result.status!=='completed'?'Analysstatus: '+turn.result.status:''}</small>
            </div>
          </div>)}
        </div>
        <form onSubmit={e=>{e.preventDefault();sendInstruction();}}>
          <label htmlFor="bi-agent-question">Instruktion till AI</label>
          <textarea id="bi-agent-question" disabled={busy} maxLength={1000} value={question} onChange={e=>setQuestion(e.target.value)} placeholder={detail.assistantEnabled?"Fråga om dokumentet, be AI förklara eller korrigera sin bedömning…":"Kontrollera exempelvis datum, belopp och saldo igen…"}/>
          <small>{detail.zeroShotEnabled?'Originalet och instruktionen skickas till AI-leverantören.':'Instruktionen skickas till AI-leverantören. Skriv inte kunduppgifter, kontonummer eller andra privata uppgifter.'}</small>
          <button type="submit" className="bi-primary" disabled={busy||!question.trim()}>Analysera</button>
        </form>
        {detail.assistantEnabled&&detail.aiEnabled&&identity?.documentType==='bank_statement'&&<button type="button" disabled={busy} onClick={prepareImport}>{preview?'Kontrollera transaktionstolkningen igen':'Förbered transaktioner för import'}</button>}
      </section>}
      <details className="bi-advanced" open={!detail.headers||undefined}><summary>Avancerat · justera tolkning</summary>
      <div className="bi-fields">
        <label>Bank / institut<select disabled={busy} value={institute} onChange={e=>{const selected=e.target.value;setManualInstitute(true);void action(async()=>{if(map.sourceRanges){const row={...detail,selectedInstitute:selected||null,version:0};setInstitute(selected);setDetail(row);await previewMapping(row,map);}else{const row=await loadDetail(detail.id,detail.signature??undefined,selected);if(!row.approved&&row.proposal)await previewMapping(row,row.proposal);}});}}><option value="">Bank ej fastställd</option>{detail.institutes.map(n=><option key={n} value={n}>{n}</option>)}</select></label>
        {Boolean(detail.layouts?.length)&&<label>Filstruktur<select disabled={busy} value={detail.signature||''} onChange={e=>open(detail.id,e.target.value)}><option value="" disabled>Välj tolkning</option>{detail.layouts!.map(l=><option key={l.signature} value={l.signature}>{l.layout.replace('\t','tabb')} · {l.headers.length} kolumner</option>)}</select></label>}
        {detail.headers&&<>{([['date','Bokföringsdatum'],['description','Beskrivning'],['amount','Signerat belopp'],['balance','Saldo (valfritt)'],['source','Bank (uttryckligt fält)'],['account','Fullständigt konto'],['currency','Valuta'],['debit','Utbetalningskolumn'],['credit','Inbetalningskolumn']] as const).map(([field,label])=><label key={field}>{label}<select disabled={busy} value={map[field]??-1} onChange={e=>edit({[field]:['balance','source','account','currency','debit','credit'].includes(field)&&Number(e.target.value)<0?null:Number(e.target.value)})}><option value={-1}>{['balance','source','account','currency','debit','credit','amount'].includes(field)?'Saknas':'Välj kolumn'}</option>{detail.headers!.map((h,i)=><option value={i} key={i}>{h}</option>)}</select></label>)}
          <label className="bi-check"><input type="checkbox" checked={map.debitNegative??false} disabled={busy} onChange={e=>edit({debitNegative:e.target.checked})}/> Utbetalningskolumnen innehåller negativa belopp</label>
          <label className="bi-check"><input type="checkbox" checked={map.invertAmount??false} disabled={busy} onChange={e=>edit({invertAmount:e.target.checked})}/> Omvända beloppstecken (signerad kolumn)</label>
          <label>Datumformat<select disabled={busy} value={map.dateFormat} onChange={e=>edit({dateFormat:e.target.value})}>{(detail.dateFormats??[map.dateFormat]).map(s=><option key={s}>{s}</option>)}</select></label>
          <label>Decimaltecken<select disabled={busy} value={map.decimalMark} onChange={e=>edit({decimalMark:e.target.value})}><option value=",">Komma</option><option value=".">Punkt</option></select></label></>}
      </div>
      {detail.raw&&<details className="bi-original"><summary>Originalets rader · {detail.raw.encoding}</summary><div className="taxora-admin-scroll"><table><thead><tr><th>Rad</th><th>Originalinnehåll</th></tr></thead><tbody>{detail.raw.lines.map((line,i)=><tr key={i}><td>{i+1}</td><td>{line}</td></tr>)}</tbody></table></div>{detail.raw.truncated&&<small>Begränsad förhandsvisning.</small>}</details>}
      </details>
      {detail.headers&&<>
        {!preview&&<div className="bi-actions"><button className="bi-primary" type="button" disabled={busy||!canValidate(map)} onClick={validate}>Validera hela filen</button></div>}
        {preview&&<section className="bi-preview"><h3>Förhandsgranskning</h3><p>{preview.start} – {preview.end}</p><div className="bi-metrics"><div><small>Utbetalningar</small><strong>{money(preview.debit)}</strong></div><div><small>Inbetalningar</small><strong>{money(preview.credit)}</strong></div></div>
          <div className="taxora-admin-scroll"><table><thead><tr><th>Datum</th><th>Text</th><th>Belopp</th></tr></thead><tbody>{preview.sample.map((row,i)=><tr key={i}><td>{row.bookingDate}</td><td>{row.description}</td><td>{money(row.amount)}</td></tr>)}</tbody></table></div>
          {preview.caseSpecific&&map.sourceRanges&&<details open><summary>AI:s radindelning – kontrollera mot originalet</summary>
            <p>{preview.count} transaktionsrader, {preview.excludedRows??0} övriga rader. Inga innehållsfyllda rader har lämnats oklassificerade. Kontrollera att alla transaktioner tillhör samma konto.</p>
            <div className="taxora-admin-scroll"><table><thead><tr><th>Källa</th><th>Rader</th><th>Tolkning</th></tr></thead><tbody>{map.sourceRanges.map((r,i)=><tr key={i}><td>{r[0]+1}</td><td>{r[1]+1}–{r[2]+1}</td><td>{['Transaktioner','Rubriker','Metadata','Summering'][r[3]]??'Oklart'}</td></tr>)}</tbody></table></div>
          </details>}
          {detail.blindTestEnabled?<p role="status">Blindtest: tolkningen har verifierats lokalt. Ingen importmall eller transaktion sparas.</p>:<>
          {!preview.caseSpecific&&!unchangedApproved&&<div className="bi-decision"><h3>Gemensam bankkunskap</h3><label className="bi-check"><input type="checkbox" checked={formatConfirmed} disabled={busy} onChange={e=>setFormatConfirmed(e.target.checked)}/> Jag har kontrollerat SEK, samtliga rader, datum och beloppstecken mot originalet. Formatet kan återanvändas globalt.</label>
          <button type="button" disabled={busy||!formatConfirmed} onClick={learn} className="bi-primary">Spara gemensam importmall</button></div>}
          {!preview.caseSpecific&&unchangedApproved&&<p role="status">Godkänd bankmall återanvänds. Ingen ny formatgranskning behövs.</p>}
          <div className="bi-decision"><h3>Importera till kundkonto</h3>
          <label className="bi-field">Verifierat kundkonto<select disabled={busy} value={account} onChange={e=>{setAccount(e.target.value);setConfirmed(false);}}><option value="">Välj verifierat konto</option>{detail.accounts.map(a=><option value={a.id} key={a.id}>{a.label} · {a.kind}</option>)}</select></label>
          {!detail.accounts.length&&<p>Inget befintligt konto. Kontot måste först identifieras med företagaren.</p>}
          <label className="bi-field">Underlag för beslut (utan kontonummer)<input disabled={busy} maxLength={500} value={reason} onChange={e=>{setReason(e.target.value);setConfirmed(false);}}/></label>
          <label className="bi-check"><input type="checkbox" checked={confirmed} disabled={busy} onChange={e=>setConfirmed(e.target.checked)}/> Jag har kontrollerat att detta är ett kontoutdrag i SEK, att kontot, datum, alla rader, beloppstecken och eventuellt saldo stämmer mot originalet. {preview.caseSpecific?' Denna tolkning gäller endast originalet.':' Mappningen får återanvändas globalt.'}</label>
          {preview.canBind&&<label className="bi-check"><input type="checkbox" checked={bindAccount} disabled={busy} onChange={e=>{setBindAccount(e.target.checked);setConfirmed(false);}}/> Återanvänd verifierad kontoidentitet för framtida filer från samma konto (endast denna organisation).</label>}
          <button type="button" disabled={busy||!confirmed||!account||!reason.trim()} onClick={resolve} className="bi-primary">{preview.caseSpecific||unchangedApproved?'Importera till verifierat konto':'Godkänn mall och importera'}</button>
          </div></>}
        </section>}
      </>}
    </div>:<div className="taxora-admin-document-list">
      {blindTest&&<p role="status">Blindtest pågår. Gemensam bankkunskap och automatisk import är pausade.</p>}
      {!blindTest&&!aiFirst&&queueLoaded&&items.length>0&&<button type="button" disabled={busy} onClick={replay}>Kontrollera väntande underlag igen</button>}
      {queueLoaded&&!items.length&&<p>Inga underlag väntar på kontroll.</p>}
      {items.map(item=><button type="button" className="taxora-admin-document-row" disabled={busy} key={item.id} onClick={()=>open(item.id)}><span className="taxora-admin-document-icon" aria-hidden="true">▤</span><span className="taxora-admin-document-identity"><strong>{item.fileName}</strong><small>{item.organization}</small></span><span>Granska ›</span></button>)}
      {total>items.length&&<p>Visar de {items.length} äldsta ärendena.</p>}
    </div>}
  </section>;
}
