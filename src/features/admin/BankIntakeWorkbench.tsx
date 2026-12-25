import { useEffect,useState } from 'react';
import './bank-intake-workbench.css';
import { BankSourceIcon } from '@/shared/ui/BankSourceIcon';
import { bankFromInstitute } from '@/shared/ui/bankIdentity';
import { intakeRequest } from '@/features/bank/bankIntakeApi';
type Mapping={date:number;description:number;amount:number;balance:number|null;dateFormat:string;decimalMark:string;source:number|null;account:number|null;currency:number|null;debit?:number|null;credit?:number|null;debitNegative?:boolean;invertAmount?:boolean};
type Entry={id:string;fileName:string;organization:string;createdAt:string};
type Detail={selectedInstitute?:string|null;dateFormats:string[];layouts?:{signature:string;layout:string;headers:string[];rowCount:number}[];raw?:{encoding:string;lines:string[];truncated:boolean}|null;id:string;fileName:string;revision:string;headers:string[]|null;signature:string|null;error:string|null;bankHint?:string|null;learnedInstitute?:string|null;institutes:string[];version:number;approved:boolean;aiEnabled:boolean;proposal:Mapping|null;accounts:{id:string;label:string;kind:string}[];suggestedAccountLabel?:string|null};
type Preview={start:string;end:string;count:number;debit:number;credit:number;previewHash:string;canBind:boolean;sample:{bookingDate:string;description:string;amount:number}[]};
type AgentResult={proposal:Mapping|null;signature:string|null;answer:string;status:string;attempts:{tool:string;result:string}[];calls:number};
type AgentTurn={question:string;result:AgentResult};
type Format={instituteHint?:string|null;signature:string;version:number;enabled:boolean;createdAt:string};
const base='/api/admin/bank-intake';
const canValidate=(mapping:Mapping)=>mapping.date>=0&&mapping.description>=0&&(mapping.amount>=0||(mapping.debit!=null&&mapping.credit!=null));
const empty:Mapping={date:-1,description:-1,amount:-1,balance:null,dateFormat:'yyyy-MM-dd',decimalMark:',',source:null,account:null,currency:null};
const returnReasons:[string,string][]=[['unreadable','Filen går inte att läsa'],['wrong_file','Det är inte ett kontoutdrag'],['incomplete','Transaktioner eller period saknas'],['other','Annat']];
const accountKinds:[string,string][]=[['business','Företagskonto'],['private','Privat konto'],['mixed','Blandat']];
const defaultReason='Kontrollerad mot originalfilen';
// Only CSV files can be re-read by the AI assistant; other files are read by structure only.
const isCsv=(d:{fileName:string})=>d.fileName.toLowerCase().endsWith('.csv');
export function BankIntakeWorkbench(){
  const [items,setItems]=useState<Entry[]>([]);const [total,setTotal]=useState(0);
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
  const [view,setView]=useState<'queue'|'formats'>('queue');
  const [newLabel,setNewLabel]=useState('');const [newKind,setNewKind]=useState('');
  const [returnReason,setReturnReason]=useState('');const [returnNote,setReturnNote]=useState('');const [returnConfirmed,setReturnConfirmed]=useState(false);
  const reload=async()=>{
    await Promise.all([
      intakeRequest<{items:Entry[];total:number}>(base).then(queue=>{setItems(queue.items);setTotal(queue.total);setQueueLoaded(true);setQueueError('');}).catch(()=>{setQueueLoaded(false);setQueueError('Importkön kunde inte hämtas. Försök igen.');}),
      intakeRequest<Format[]>('/api/admin/bank-formats').then(registry=>{setFormats(registry);setFormatError('');}).catch(()=>setFormatError('Mallhistoriken kunde inte hämtas. Försök igen.'))
    ]);
  };
  useEffect(()=>{void reload().catch(e=>setError(e.message));},[]);
  const action=async(fn:()=>Promise<void>)=>{if(busy)return;setBusy(true);setError('');setMessage('');try{await fn();}catch(e){setError(e instanceof Error?e.message:'Åtgärden misslyckades.');}finally{setBusy(false);}};
  const loadDetail=async(id:string,signature?:string,selectedInstitute?:string)=>{
    const params=new URLSearchParams();if(signature)params.set('signature',signature);if(selectedInstitute!==undefined)params.set('institute',selectedInstitute);
    const row=await intakeRequest<Detail>(base+'/'+id+(params.size?'?'+params.toString():''));
    setAnalysis(row.approved?'approved':row.proposal?'fallback':row.headers?'manual':'unreadable');
    setDetail(row);setMap(row.proposal??empty);setInstitute(row.selectedInstitute??'');
    setPreview(null);setConfirmed(false);setFormatConfirmed(false);setBindAccount(false);setReason(defaultReason);
    setAccount(row.accounts.length?'':'new');setNewLabel(row.suggestedAccountLabel??'');setNewKind('');
    setReturnReason(row.headers?'':'unreadable');setReturnNote('');setReturnConfirmed(false);
    if(row.approved&&row.proposal&&row.signature){
      try{const p=await intakeRequest<Preview>(base+'/'+row.id+'/preview','POST',{revision:row.revision,mapping:row.proposal,signature:row.signature});setPreview(p);setBindAccount(p.canBind);}
      catch{setMessage('Den godkända mallen kunde inte validera detta underlag. Kontrollera avvikelsen.');}
    }
    return row;
  };
  const previewMapping=async(row:Detail,mapping:Mapping)=>{
    setPreview(null);setConfirmed(false);setFormatConfirmed(false);setBindAccount(false);
    if(!row.signature||!canValidate(mapping))return;
    const p=await intakeRequest<Preview>(base+'/'+row.id+'/preview','POST',{revision:row.revision,mapping,signature:row.signature});
    setPreview(p);setBindAccount(p.canBind);
  };
  const propose=async(row:Detail,instruction:string,current:Mapping|null=null)=>{
    let selected=row;let mapping=current??row.proposal;
    const result=await intakeRequest<AgentResult>(base+'/'+row.id+'/analyze','POST',{revision:row.revision,question:instruction,signature:row.signature,mapping:current??row.proposal,history:current?turns.slice(-3).map(t=>({question:t.question,answer:t.result.answer})):[]},100_000);
    setTurns(old=>[...old,{question:instruction,result}].slice(-8));
    if(result.proposal&&result.signature){
      if(result.signature!==row.signature)selected=await loadDetail(row.id,result.signature,row.selectedInstitute??undefined);
      mapping=result.proposal;setMap(mapping);setAnalysis('ai');
    }else{
      setAnalysis(mapping?'fallback':row.headers?'manual':'unreadable');
      setMap(mapping??empty);
    }
    if(mapping)await previewMapping(selected,mapping);
  };
  const open=(id:string,signature?:string)=>void action(async()=>{
    setTurns([]);setQuestion('');
    const row=await loadDetail(id,signature);
    if(!signature&&!row.approved&&row.aiEnabled&&(row.headers||isCsv(row))){
      // A failed or slow AI call must never block the identified structure.
      try{await propose(row,'Undersök underlaget, sök tidigare kunskap och testa en säker tolkning.');}
      catch(e){setMessage((e instanceof Error?e.message:'AI-analysen misslyckades.')+' Taxora använder den identifierade kolumnstrukturen.');if(row.proposal)await previewMapping(row,row.proposal);}
    }
    else if(!row.approved&&row.proposal)await previewMapping(row,row.proposal);
  });
  const edit=(change:Partial<Mapping>)=>{setMap(old=>({...old,...change}));setAnalysis('manual');setFormatConfirmed(false);setPreview(null);setConfirmed(false);setBindAccount(false);};
    const sendInstruction=()=>void action(async()=>{
    if(!detail||!question.trim())return;
    const instruction=question.trim();setQuestion('');
    await propose(detail,instruction,map);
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
    const creating=account==='new';
    if(creating&&(!newLabel.trim()||!newKind))return;
    const result=await intakeRequest<{message:string}>(base+'/'+detail.id+'/resolve','POST',{revision:detail.revision,mapping:map,
      accountId:creating?'00000000-0000-0000-0000-000000000000':account,newAccountLabel:creating?newLabel.trim():null,newAccountKind:creating?newKind:null,
      expectedVersion:detail.version,previewHash:preview.previewHash,reason:reason.trim(),confirmed,bindAccount,instituteHint:institute||null,signature:detail.signature});
    setDetail(null);setPreview(null);setMessage(result.message);await reload();
    try{const r=await replayPending();if(r.imported)setMessage(result.message+' '+r.imported+' ytterligare underlag importerades automatiskt.');}catch{setMessage(result.message+' Återbearbetningen kunde inte slutföras.');}
  });
  const returnToCustomer=()=>void action(async()=>{if(!detail||!returnReason||!returnConfirmed)return;
    const result=await intakeRequest<{message:string}>(base+'/'+detail.id+'/return','POST',{revision:detail.revision,reason:returnReason,note:returnNote.trim()||null,confirmed:true});
    setDetail(null);setPreview(null);setMessage(result.message);await reload();
  });
  const revise=(f:Format,restoreVersion:number|null)=>void action(async()=>{
    const current=formats.filter(x=>x.signature===f.signature).reduce((max,x)=>Math.max(max,x.version),0);
    await intakeRequest('/api/admin/bank-formats/'+f.signature+'/revision','POST',{expectedVersion:current,restoreVersion});await reload();
    setMessage(restoreVersion===null?'Importmallen har pausats.':'En ny version med tidigare godkänd mappning har sparats.');
  });
  const unchangedApproved=Boolean(detail?.approved&&detail.proposal&&JSON.stringify(detail.proposal)===JSON.stringify(map));
  const money=(n:number)=>n.toLocaleString('sv-SE',{style:'currency',currency:'SEK'});
  return <section className="taxora-admin-panel">
    <div className="taxora-admin-work-filters">
      <button type="button" aria-pressed={view==='queue'} disabled={busy} onClick={()=>{setView('queue');setDetail(null);setError('');setMessage('');}}>Underlag att kontrollera ({queueLoaded?total:'–'})</button>
      <button type="button" aria-pressed={view==='formats'} disabled={busy} onClick={()=>{setView('formats');setDetail(null);setError('');setMessage('');}}>Gemensam bankkunskap</button>
    </div>
    {(queueError||formatError)&&<div role="alert"><p>{queueError||formatError}</p><button type="button" disabled={busy} onClick={()=>void action(reload)}>Försök igen</button></div>}
    {error&&<p role="alert" className="taxora-admin-error">{error}</p>}
    {message&&<p role="status">{message}</p>}
    {busy&&<p role="status">Bearbetar …</p>}
    {view==='formats'?<div className="taxora-admin-document-list">
      {!formatError&&!formats.length&&<p>Inga godkända mallar ännu.</p>}
      {[...formats].sort((a,b)=>(a.instituteHint||'').localeCompare(b.instituteHint||'','sv')||a.signature.localeCompare(b.signature)||b.version-a.version).map(f=>{const latest=Math.max(...formats.filter(x=>x.signature===f.signature).map(x=>x.version));
        return <article key={f.signature+f.version} className="taxora-admin-action-row"><span>{f.instituteHint&&<BankSourceIcon bank={bankFromInstitute(f.instituteHint)}/>}<strong>{f.instituteHint||"Format"} {f.signature.slice(0,12)} · v{f.version}</strong><small>{f.version===latest?(f.enabled?'Aktiv':'Pausad'):'Historik'}</small></span>
          {f.enabled&&<button type="button" disabled={busy} onClick={()=>revise(f,f.version===latest?null:f.version)}>{f.version===latest?'Pausa':'Återställ som ny version'}</button>}</article>;})}
    </div>:detail?<div className="bi-review">
      <div className="bi-toolbar"><button type="button" disabled={busy} onClick={()=>{setDetail(null);setPreview(null);setError('');setMessage('');}}>‹ Tillbaka</button><a href={base+'/'+detail.id+'/original'} download>Originalfil ↓</a></div>
      <header className="bi-heading">
        <div className="bi-bank"><BankSourceIcon bank={bankFromInstitute(institute||detail.bankHint||'')}/><div><h2>{institute||detail.bankHint||'Kontoutdrag'}</h2><small>{detail.fileName}</small></div></div>
        <span className={'bi-state '+(preview?'bi-ok':'')}>{busy?'Analyserar…':preview?'Validerat underlag':detail.headers?'Format identifierat':'Behöver kontroll'}</span>
      </header>
      <div className="bi-metrics">
        <div><small>Transaktioner i filen</small><strong>{preview?.count??detail.layouts?.find(l=>l.signature===detail.signature)?.rowCount??'–'}</strong></div>
        <div><small>Validering</small><strong>{preview?'Godkänd':'Ej klar'}</strong></div>
        <div><small>Gemensam bankkunskap</small><strong>{unchangedApproved?'Godkänt format':'Nytt format'}</strong></div>
      </div>
      <div className="bi-analysis" role="status"><strong>{busy?'Bearbetar underlaget':analysis==='ai'?'AI-tolkning':analysis==='approved'?'Godkänd bankmall':analysis==='fallback'?'Automatiskt formatförslag':analysis==='manual'?'Manuell tolkning':'Formatet behöver granskas'}</strong>
      <p>{busy?'Taxora analyserar och kontrollerar filen.':analysis==='fallback'?'AI gav inget validerat förslag. Taxora använder den identifierade kolumnstrukturen.':analysis==='ai'?'AI har föreslagit en mappning.':analysis==='approved'?'Tidigare godkänd kunskap återanvänds.':analysis==='unreadable'?'Ingen säker filstruktur hittades. Originalet ligger kvar.':'Kontrollera tolkningen innan import.'}{!busy&&preview?' Samtliga transaktioner har validerats.':''}</p>
      </div>
      {!busy&&!detail.headers&&<section className="bi-unreadable" role="alert">
        <h3>Taxora kunde inte läsa filen</h3>
        <p>Ingen tabell med rubriker (datum, text, belopp) hittades. Det går inte att rätta här. Ladda ned originalet och kontrollera det, och be sedan kunden om en ny fil nedan.</p>
        <p><small>Har banken ett nytt exportformat? Skicka originalet till utveckling, så lägger vi till stöd för det.</small></p>
      </section>}
      {detail.aiEnabled&&(detail.headers||isCsv(detail))&&<section className="bi-agent">
        <h3>Taxora AI · Analysassistent</h3>
        <p>Be AI undersöka filen, testa en annan tolkning eller förklara ett valideringsfel. Inga ändringar sparas utan ditt godkännande.</p>
        <div className="bi-agent-thread" aria-live="polite">
          {turns.map((turn,i)=><div className="bi-agent-turn" key={i}>
            <div className="bi-agent-question">{turn.question}</div>
            <div className="bi-agent-answer">
              <strong>Taxora AI</strong>
              {turn.result.attempts.length>0&&<details><summary>Utförda verktyg ({turn.result.attempts.length})</summary><ul>{turn.result.attempts.map((a,j)=><li key={j}>{a.tool}: {a.result}</li>)}</ul></details>}
              <p>{turn.result.answer||'Ingen färdig förklaring från modellen.'}</p>
              <small>{turn.result.proposal?'AI har testat en giltig mappning.':'Ingen validerad AI-mappning i detta försök.'} {turn.result.status!=='completed'?'Analysstatus: '+turn.result.status:''}</small>
            </div>
          </div>)}
        </div>
        <form onSubmit={e=>{e.preventDefault();sendInstruction();}}>
          <label htmlFor="bi-agent-question">Instruktion till AI</label>
          <textarea id="bi-agent-question" disabled={busy} maxLength={1000} value={question} onChange={e=>setQuestion(e.target.value)} placeholder="Kontrollera exempelvis datum, belopp och saldo igen…"/>
          <small>Instruktionen skickas till AI-leverantören. Skriv inte kunduppgifter, kontonummer eller andra privata uppgifter.</small>
          <button type="submit" className="bi-primary" disabled={busy||!question.trim()}>Analysera</button>
        </form>
      </section>}
      <details className="bi-advanced" open={!detail.headers||undefined}><summary>Avancerat · justera tolkning</summary>
      <div className="bi-fields">
        <label>Bank / institut<select disabled={busy} value={institute} onChange={e=>{const selected=e.target.value;void action(async()=>{const row=await loadDetail(detail.id,detail.signature??undefined,selected);if(!row.approved&&row.proposal)await previewMapping(row,row.proposal);});}}><option value="">Okänd bank</option>{detail.institutes.map(n=><option key={n} value={n}>{n}</option>)}</select></label>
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
        {preview&&<section className="bi-preview"><h3>Steg 1 · Stämmer tolkningen?</h3><p>{preview.start} – {preview.end} · {preview.count} transaktioner</p><div className="bi-metrics"><div><small>Utbetalningar</small><strong>{money(preview.debit)}</strong></div><div><small>Inbetalningar</small><strong>{money(preview.credit)}</strong></div></div>
          <div className="taxora-admin-scroll"><table><thead><tr><th>Datum</th><th>Text</th><th>Belopp</th></tr></thead><tbody>{preview.sample.map((row,i)=><tr key={i}><td>{row.bookingDate}</td><td>{row.description}</td><td>{money(row.amount)}</td></tr>)}</tbody></table></div>
          {!unchangedApproved&&<details className="bi-decision"><summary>Spara bara formatet, utan att importera</summary><label className="bi-check"><input type="checkbox" checked={formatConfirmed} disabled={busy} onChange={e=>setFormatConfirmed(e.target.checked)}/> Jag har kontrollerat SEK, samtliga rader, datum och beloppstecken mot originalet. Formatet kan återanvändas globalt.</label>
          <button type="button" disabled={busy||!formatConfirmed} onClick={learn}>Spara gemensam importmall</button></details>}
          {unchangedApproved&&<p role="status">Godkänd bankmall återanvänds. Ingen ny formatgranskning behövs.</p>}
          <div className="bi-decision"><h3>Steg 2 · Importera och meddela kunden</h3>
          <label className="bi-field">Kundens bankkonto<select disabled={busy} value={account} onChange={e=>{setAccount(e.target.value);setConfirmed(false);}}><option value="">Välj konto</option>{detail.accounts.map(a=><option value={a.id} key={a.id}>{a.label} · {a.kind}</option>)}<option value="new">+ Nytt konto från filen</option></select></label>
          {account==='new'&&<div className="bi-new-account">
            <label className="bi-field">Kontonamn<input disabled={busy} maxLength={80} value={newLabel} placeholder="Swedbank ····1234" onChange={e=>{setNewLabel(e.target.value);setConfirmed(false);}}/></label>
            <fieldset disabled={busy}><legend>Typ av konto</legend>{accountKinds.map(([v,l])=><label key={v} className="bi-check"><input type="radio" name="bi-kind" checked={newKind===v} onChange={()=>{setNewKind(v);setConfirmed(false);}}/> {l}</label>)}</fieldset>
            <small>Kontrollera i originalet vems konto det är. Fråga företagaren om du är osäker på typen.</small>
          </div>}
          <label className="bi-field">Anteckning för historiken (utan kontonummer)<input disabled={busy} maxLength={500} value={reason} onChange={e=>{setReason(e.target.value);setConfirmed(false);}}/></label>
          {preview.canBind?<label className="bi-check"><input type="checkbox" checked={bindAccount} disabled={busy} onChange={e=>{setBindAccount(e.target.checked);setConfirmed(false);}}/> Importera kundens kommande kontoutdrag från detta konto automatiskt (rekommenderas)</label>
            :<p><small>Filen saknar clearing- och kontonummer i text, så kommande filer från kontot behöver kontrolleras här igen.</small></p>}
          <label className="bi-check"><input type="checkbox" checked={confirmed} disabled={busy} onChange={e=>setConfirmed(e.target.checked)}/> Jag har kontrollerat att detta är ett kontoutdrag i SEK och att konto, datum, alla rader, beloppstecken och eventuellt saldo stämmer mot originalet.</label>
          <button type="button" disabled={busy||!confirmed||!account||!reason.trim()||(account==='new'&&(!newLabel.trim()||!newKind))} onClick={resolve} className="bi-primary">Godkänn, importera och meddela kunden</button>
          <small>Kunden får en notis om att transaktionerna finns i Taxora.</small>
          </div>
        </section>}
      </>}
      <details className="bi-return" open={!detail.headers||undefined}><summary>Be kunden om en ny fil</summary>
        <p>Används när filen inte går att importera. Ärendet stängs utan import och kunden får en notis med instruktion.</p>
        <fieldset disabled={busy}>
          <label className="bi-field">Anledning<select value={returnReason} onChange={e=>{setReturnReason(e.target.value);setReturnConfirmed(false);}}><option value="">Välj anledning</option>{returnReasons.map(([v,l])=><option key={v} value={v}>{l}</option>)}</select></label>
          <label className="bi-field">Meddelande till kunden (valfritt)<input maxLength={200} value={returnNote} placeholder="Exportera gärna som CSV från internetbanken." onChange={e=>setReturnNote(e.target.value)}/></label>
          <label className="bi-check"><input type="checkbox" checked={returnConfirmed} onChange={e=>setReturnConfirmed(e.target.checked)}/> Stäng ärendet och skicka besked till kunden</label>
        </fieldset>
        <button type="button" className="bi-primary" disabled={busy||!returnReason||!returnConfirmed} onClick={returnToCustomer}>Skicka besked till kunden</button>
      </details>
    </div>:<div className="taxora-admin-document-list">
      {queueLoaded&&items.length>0&&<button type="button" disabled={busy} onClick={replay}>Kontrollera väntande underlag igen</button>}
      {queueLoaded&&!items.length&&<p>Inga underlag väntar på kontroll.</p>}
      {items.map(item=><button type="button" className="taxora-admin-document-row" disabled={busy} key={item.id} onClick={()=>open(item.id)}><span className="taxora-admin-document-icon" aria-hidden="true">▤</span><span className="taxora-admin-document-identity"><strong>{item.fileName}</strong><small>{item.organization}</small></span><span>Granska ›</span></button>)}
      {total>items.length&&<p>Visar de {items.length} äldsta ärendena.</p>}
    </div>}
  </section>;
}
