import { useEffect,useState } from 'react';
import { BankSourceIcon } from '@/shared/ui/BankSourceIcon';
import { bankFromInstitute } from '@/shared/ui/bankIdentity';
import { intakeRequest } from '@/features/bank/bankIntakeApi';
type Mapping={date:number;description:number;amount:number;balance:number|null;dateFormat:string;decimalMark:string;source:number|null;account:number|null;currency:number|null};
type Entry={id:string;fileName:string;organization:string;createdAt:string};
type Detail={selectedInstitute?:string|null;dateFormats:string[];layouts?:{signature:string;layout:string;headers:string[];rowCount:number}[];raw?:{encoding:string;lines:string[];truncated:boolean}|null;id:string;fileName:string;revision:string;headers:string[]|null;signature:string|null;error:string|null;bankHint?:string|null;learnedInstitute?:string|null;institutes:string[];version:number;approved:boolean;aiEnabled:boolean;proposal:Mapping|null;accounts:{id:string;label:string;kind:string}[]};
type Preview={start:string;end:string;count:number;debit:number;credit:number;previewHash:string;canBind:boolean;sample:{bookingDate:string;description:string;amount:number}[]};
type Format={instituteHint?:string|null;signature:string;version:number;enabled:boolean;createdAt:string};
const base='/api/admin/bank-intake';
const empty:Mapping={date:-1,description:-1,amount:-1,balance:null,dateFormat:'yyyy-MM-dd',decimalMark:',',source:null,account:null,currency:null};
export function BankIntakeWorkbench(){
  const [items,setItems]=useState<Entry[]>([]);const [total,setTotal]=useState(0);
  const [queueLoaded,setQueueLoaded]=useState(false);const [queueError,setQueueError]=useState('');const [formatError,setFormatError]=useState('');
  const [formats,setFormats]=useState<Format[]>([]);
  const [detail,setDetail]=useState<Detail|null>(null);const [map,setMap]=useState<Mapping>(empty);
  const [institute,setInstitute]=useState('');
  const [account,setAccount]=useState('');const [reason,setReason]=useState('');const [confirmed,setConfirmed]=useState(false);
  const [formatConfirmed,setFormatConfirmed]=useState(false);
  const [preview,setPreview]=useState<Preview|null>(null);const [bindAccount,setBindAccount]=useState(false);
  const [busy,setBusy]=useState(false);const [error,setError]=useState('');const [message,setMessage]=useState('');
  const [view,setView]=useState<'queue'|'formats'>('queue');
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
    setDetail(row);setMap(row.proposal??empty);setInstitute(row.selectedInstitute??'');
    setPreview(null);setConfirmed(false);setFormatConfirmed(false);setBindAccount(false);setReason('');setAccount('');
    if(row.approved&&row.proposal&&row.signature){
      try{setPreview(await intakeRequest<Preview>(base+'/'+row.id+'/preview','POST',{revision:row.revision,mapping:row.proposal,signature:row.signature}));}
      catch{setMessage('Den godkända mallen kunde inte validera detta underlag. Kontrollera avvikelsen.');}
    }
    return row;
  };
  const propose=async(row:Detail,selectedOnly=false)=>{
    const result=await intakeRequest<{proposal:Mapping|null;signature:string|null}>(base+'/'+row.id+'/suggest','POST',{revision:row.revision,mapping:null,signature:selectedOnly?row.signature:null});
    if(result.proposal&&result.signature){
      if(result.signature!==row.signature)await loadDetail(row.id,result.signature,row.selectedInstitute??undefined);
      setMap(result.proposal);setPreview(null);setConfirmed(false);setFormatConfirmed(false);setBindAccount(false);
      setMessage('AI har tolkat filstrukturen. Kontrollera förslaget mot originalet.');
    }else setMessage('AI hittade ingen validerad tolkning. Originalet ligger kvar för kontroll.');
  };
  const open=(id:string,signature?:string)=>void action(async()=>{
    const row=await loadDetail(id,signature);
    if(!signature&&!row.approved&&row.aiEnabled)await propose(row);
  });
  const edit=(change:Partial<Mapping>)=>{setMap(old=>({...old,...change}));setFormatConfirmed(false);setPreview(null);setConfirmed(false);setBindAccount(false);};
  const suggest=()=>void action(async()=>{if(detail)await propose(detail,Boolean(detail.signature));});
  const validate=()=>void action(async()=>{if(!detail)return;setPreview(null);setConfirmed(false);setFormatConfirmed(false);setPreview(await intakeRequest<Preview>(base+'/'+detail.id+'/preview','POST',{revision:detail.revision,mapping:map,signature:detail.signature}));});
  const replayPending=async()=>{
    const result=await intakeRequest<{imported:number;conflicts:number;checkedCount:number}>(base+'/replay','POST',{});
    await reload();return result;
  };
  const replay=()=>void action(async()=>{const r=await replayPending();setMessage(`${r.checkedCount} underlag kontrollerade, ${r.imported} importerade automatiskt, ${r.conflicts} samtidiga konflikter.`);});
  const learn=()=>void action(async()=>{if(!detail||!preview||!formatConfirmed)return;
    const result=await intakeRequest<{version:number;message:string}>(base+'/'+detail.id+'/learn','POST',{revision:detail.revision,mapping:map,accountId:'00000000-0000-0000-0000-000000000000',expectedVersion:detail.version,previewHash:preview.previewHash,confirmed:true,instituteHint:institute||null,signature:detail.signature});
    setDetail({...detail,version:result.version,approved:true,proposal:map,learnedInstitute:institute||null});setMessage(result.message);setFormatConfirmed(false);await reload();
    try{const r=await replayPending();if(r.imported){setDetail(null);setPreview(null);setMessage(result.message+' '+r.imported+' väntande underlag importerades automatiskt.');}}catch{setMessage(result.message+' Återbearbetningen kunde inte slutföras. Använd Kontrollera väntande underlag igen.');}
  });
  const resolve=()=>void action(async()=>{if(!detail||!preview||!confirmed||!account||!reason.trim())return;
    const result=await intakeRequest<{message:string}>(base+'/'+detail.id+'/resolve','POST',{revision:detail.revision,mapping:map,accountId:account,
      expectedVersion:detail.version,previewHash:preview.previewHash,reason:reason.trim(),confirmed,bindAccount,instituteHint:institute||null,signature:detail.signature});
    setDetail(null);setPreview(null);setMessage(result.message);await reload();
    try{const r=await replayPending();if(r.imported)setMessage(result.message+' '+r.imported+' ytterligare underlag importerades automatiskt.');}catch{setMessage(result.message+' Återbearbetningen kunde inte slutföras.');}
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
      <button type="button" aria-pressed={view==='queue'} onClick={()=>{setView('queue');setDetail(null);}}>Underlag att kontrollera ({queueLoaded?total:'–'})</button>
      <button type="button" aria-pressed={view==='formats'} onClick={()=>{setView('formats');setDetail(null);}}>Gemensam bankkunskap</button>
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
    </div>:detail?<div className="support-card">
      <button type="button" disabled={busy} onClick={()=>{setDetail(null);setPreview(null);}}>Tillbaka till kön</button>
      <h2>{detail.fileName}</h2><a href={base+'/'+detail.id+'/original'} download>Ladda ned original</a>
      {detail.bankHint&&<p><BankSourceIcon bank={bankFromInstitute(detail.bankHint)}/> <strong>Möjlig bank: {detail.bankHint}</strong> · Kontrollera mot originalet. Förslaget verifierar inte kundkontot.</p>}
      {detail.learnedInstitute&&<p><BankSourceIcon bank={bankFromInstitute(detail.learnedInstitute)}/> Tidigare granskat format: {detail.learnedInstitute}. Samma filstruktur kan användas av flera banker.</p>}
      {detail.raw&&<details open={!detail.headers}><summary>Inspektera originalfil · {detail.raw.encoding}</summary><div className="taxora-admin-scroll"><table><thead><tr><th>Rad</th><th>Originalinnehåll</th></tr></thead><tbody>{detail.raw.lines.map((line,i)=><tr key={i}><td>{i+1}</td><td style={{whiteSpace:'pre-wrap',overflowWrap:'anywhere'}}>{line}</td></tr>)}</tbody></table></div>{detail.raw.truncated&&<small>Begränsad förhandsvisning. Ladda ned originalet för samtliga rader.</small>}</details>}
      {Boolean(detail.layouts?.length)&&<label>Filstruktur<select disabled={busy} value={detail.signature||''} onChange={e=>open(detail.id,e.target.value)}><option value="" disabled>Välj tolkning</option>{detail.layouts!.map(l=><option key={l.signature} value={l.signature}>{l.layout.replace('\t','tabb')} · {l.headers.length} kolumner · {l.rowCount} rader</option>)}</select></label>}
      {detail.aiEnabled&&!detail.approved&&<button type="button" disabled={busy} onClick={suggest}>Tolka med AI</button>}
      {!detail.headers?<p role="status">Filstrukturen kunde inte läsas säkert ({detail.error||'okänt format'}). Originalet ligger kvar i kön. Inspektera raderna ovan för att identifiera formatet; ingen import eller mall har godkänts.</p>:<>
        <label>Bank / institut (valfritt, verifiera mot originalet)<select disabled={busy} value={institute} onChange={e=>{const selected=e.target.value;void action(async()=>{await loadDetail(detail.id,detail.signature??undefined,selected);});}}><option value="">Ingen gemensam bankledtråd</option>{detail.institutes.map(n=><option key={n} value={n}>{n}</option>)}</select></label>
        <p>{detail.approved?'Tidigare godkänd importmall':'Föreslagen kolumnmappning'} · Kontrollera mot originalet.</p>
        <div className="support-fields">{([['date','Bokföringsdatum'],['description','Beskrivning'],['amount','Signerat belopp'],['balance','Saldo (valfritt)'],['source','Bank (uttryckligt fält)'],['account','Fullständigt konto (uttryckligt fält)'],['currency','Valuta (uttryckligt fält)']] as const).map(([field,label])=><label key={field}>{label}<select disabled={busy} value={map[field]??-1} onChange={e=>edit({[field]:['balance','source','account','currency'].includes(field)&&Number(e.target.value)<0?null:Number(e.target.value)})}><option value={-1}>{['balance','source','account','currency'].includes(field)?'Saknas':'Välj kolumn'}</option>{detail.headers!.map((h,i)=><option value={i} key={i}>{h}</option>)}</select></label>)}
          <label>Datumformat<select disabled={busy} value={map.dateFormat} onChange={e=>edit({dateFormat:e.target.value})}>{(detail.dateFormats??[map.dateFormat]).map(s=><option key={s}>{s}</option>)}</select></label>
          <label>Decimaltecken<select disabled={busy} value={map.decimalMark} onChange={e=>edit({decimalMark:e.target.value})}><option value=",">Komma</option><option value=".">Punkt</option></select></label>
        </div>
        <button type="button" disabled={busy||[map.date,map.description,map.amount].some(i=>i<0)} onClick={validate}>Validera hela filen</button>
        {preview&&<section className="support-card"><h3>Förhandsgranskning</h3><p>{preview.count} transaktioner · {preview.start} – {preview.end} (observerat datumintervall)</p><p>Ut: {money(preview.debit)} · In: {money(preview.credit)}</p>
          <div className="taxora-admin-scroll"><table><thead><tr><th>Datum</th><th>Text</th><th>Belopp</th></tr></thead><tbody>{preview.sample.map((row,i)=><tr key={i}><td>{row.bookingDate}</td><td>{row.description}</td><td>{money(row.amount)}</td></tr>)}</tbody></table></div>
          {!unchangedApproved&&<><label><input type="checkbox" checked={formatConfirmed} disabled={busy} onChange={e=>setFormatConfirmed(e.target.checked)}/> Jag har kontrollerat SEK, samtliga rader, datum och beloppstecken mot originalet. Formatet kan återanvändas globalt.</label>
          <button type="button" disabled={busy||!formatConfirmed} onClick={learn}>Spara gemensam importmall</button></>}
          {unchangedApproved&&<p role="status">Godkänd bankmall återanvänds. Ingen ny formatgranskning behövs.</p>}
          <h3>Importera till kundkonto</h3>
          <label>Verifierat kundkonto<select disabled={busy} value={account} onChange={e=>{setAccount(e.target.value);setConfirmed(false);}}><option value="">Välj verifierat konto</option>{detail.accounts.map(a=><option value={a.id} key={a.id}>{a.label} · {a.kind}</option>)}</select></label>
          {!detail.accounts.length&&<p>Inget befintligt konto. Kontot måste först identifieras med företagaren.</p>}
          <label>Underlag för beslut (utan kontonummer)<input disabled={busy} maxLength={500} value={reason} onChange={e=>{setReason(e.target.value);setConfirmed(false);}}/></label>
          <label><input type="checkbox" checked={confirmed} disabled={busy} onChange={e=>setConfirmed(e.target.checked)}/> Jag har kontrollerat att detta är ett kontoutdrag i SEK, att kontot, datum, alla rader, beloppstecken och eventuellt saldo stämmer mot originalet. Mappningen får återanvändas globalt.</label>
          {preview.canBind&&<label><input type="checkbox" checked={bindAccount} disabled={busy} onChange={e=>{setBindAccount(e.target.checked);setConfirmed(false);}}/> Återanvänd verifierad kontoidentitet för framtida filer från samma konto (endast denna organisation).</label>}
          <button type="button" disabled={busy||!confirmed||!account||!reason.trim()} onClick={resolve}>{unchangedApproved?'Importera till verifierat konto':'Godkänn mall och importera'}</button>
        </section>}
      </>}
    </div>:<div className="taxora-admin-document-list">
      {queueLoaded&&items.length>0&&<button type="button" disabled={busy} onClick={replay}>Kontrollera väntande underlag igen</button>}
      {queueLoaded&&!items.length&&<p>Inga underlag väntar på kontroll.</p>}
      {items.map(item=><button type="button" className="taxora-admin-document-row" disabled={busy} key={item.id} onClick={()=>open(item.id)}><span className="taxora-admin-document-icon" aria-hidden="true">▤</span><span className="taxora-admin-document-identity"><strong>{item.fileName}</strong><small>{item.organization}</small></span><span>Granska ›</span></button>)}
      {total>items.length&&<p>Visar de {items.length} äldsta ärendena.</p>}
    </div>}
  </section>;
}
