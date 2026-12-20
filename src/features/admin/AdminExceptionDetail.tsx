import { useEffect, useState } from 'react';
import { AgencyOriginalPreview } from '@/features/agency-portal/AgencyOriginalPreview';
import '@/features/agency-portal/agency-portal.css';
import '@/features/admin/support-workbench.css';

type Detail = {categoryLabels:Record<string,string>;id:string;organization:string;fileName:string;contentType:string;kind:string;period:string|null;documentDate:string|null;supplier:string|null;currency:string|null;grossAmount:number|null;vatAmount:number|null;analysisState:string;postingHintState:string|null;postingHintsJson:string|null;revision:string};
type Fields={kind:string;supplier:string;date:string;month:string;currency:string;gross:string;vat:string;category:string;test:boolean;reason:string};
const legacyLabels:Record<string,string>={fuel:'Drivmedel',vehicle_wash:'Biltvätt',vehicle_repair:'Bilservice och reparation',vehicle_insurance:'Bilförsäkring',vehicle_lease:'Leasing',congestion_tax:'Trängselskatt',mobile_phone:'Mobiltelefon',accounting_service:'Redovisningstjänster',unknown:'Övrigt / manuell kontering'};
const kinds:Record<string,string>={receipt:'Kvitto',invoice:'Faktura',other:'Övrigt'};
const hint=(json:string|null)=>{try{return JSON.parse(json??'null')??{};}catch{return {};}};
const amount=(n:number|null)=>n===null?'':String(n);
const message=(status:number)=>status===401||status===403?'Adminsessionen har gått ut eller behörighet saknas.':status===404||status===409?'Ärendet har ändrats. Uppdatera listan.':'Kunde inte behandla ärendet.';
const decimal=(s:string)=>/^-?\d{1,10}([.,]\d{1,2})?$/.test(s.trim())?Number(s.trim().replace(',','.')):null;
export type CorrectionRow={id:string;documentId:string;actorId:string;createdAt:string;organization:string;fileName:string;beforeJson:string;afterJson:string;reason:string};
export function CorrectionHistory({items}:{items:CorrectionRow[]}){
  return <section className="support-card"><h2>Åtgärdshistorik</h2>{items.length===0?<p>Inga korrigeringar ännu.</p>:items.map(row=>{
    const before=hint(row.beforeJson),after=hint(row.afterJson);
    const fields=[['supplier','Leverantör'],['documentDate','Datum'],['period','Period'],['kind','Dokumenttyp'],['currency','Valuta'],['grossAmount','Belopp'],['vatAmount','Moms'],['analysisState','Tolkning']];
    return <article key={row.id}><strong>{row.fileName} · {row.organization}</strong><p>{new Date(row.createdAt).toLocaleString('sv-SE')} · {row.reason}</p><small>Handläggare: {row.actorId}</small><details><summary>Visa ändrade uppgifter</summary><dl>{fields.filter(([k])=>before[k]!==after[k]).map(([k,label])=><div key={k}><dt>{label}</dt><dd>{String(before[k]??'Saknas')} → {String(after[k]??'Saknas')}</dd></div>)}<dt>Kostnadstyp</dt><dd>{legacyLabels[hint(before.postingHintsJson).category]??'Saknas'} → {legacyLabels[hint(after.postingHintsJson).category]??'Saknas'}</dd></dl></details></article>;
  })}</section>;
}
export function AdminExceptionDetail({id,canCorrect,onBack,onPrevious,onNext,onCorrected}:{id:string;canCorrect:boolean;onBack:()=>void;onPrevious?:()=>void;onNext?:()=>void;onCorrected:(message:string)=>void}) {
  const [detail,setDetail]=useState<Detail|null>(null);
  const [fields,setFields]=useState<Fields|null>(null);
  const [open,setOpen]=useState(false);
  const [ready,setReady]=useState(false);
  const [confirmed,setConfirmed]=useState(false);
  const [busy,setBusy]=useState(false);
  const [error,setError]=useState('');
  useEffect(()=>{
    const controller=new AbortController();
    fetch('/api/admin/exceptions/'+id,{credentials:'include',cache:'no-store',signal:controller.signal})
      .then(async r=>{if(!r.ok)throw Error(message(r.status));const d:Detail=await r.json();if(!controller.signal.aborted){
        setDetail(d);const h=hint(d.postingHintsJson);
        setFields({kind:d.kind,supplier:d.supplier??'',date:d.documentDate??'',month:d.period?.slice(0,7)??d.documentDate?.slice(0,7)??'',currency:d.currency??'',gross:amount(d.grossAmount),vat:amount(d.vatAmount),category:Object.hasOwn(d.categoryLabels,h.category)?h.category:'',test:h.isTestDocument===true,reason:''});}})
      .catch(e=>{if(!controller.signal.aborted)setError(e.message);});
    return ()=>controller.abort();
  },[id]);
  const edit=<K extends keyof Fields>(key:K,value:Fields[K])=>{setFields(f=>f?{...f,[key]:value}:f);setConfirmed(false);};
  const gross=decimal(fields?.gross??''),vat=decimal(fields?.vat??'');
  const valid=!!fields&&!!fields.supplier.trim()&&!!fields.date&&!!fields.month&&/^[A-Z]{3}$/.test(fields.currency)&&gross!==null&&vat!==null&&Math.abs(vat)<=Math.abs(gross)&&(vat===0||Math.sign(vat)===Math.sign(gross))&&!!detail&&Object.hasOwn(detail.categoryLabels,fields.category);
  const save=async()=>{
    if(!detail||!fields||!valid||!confirmed||!ready||busy||!canCorrect)return;
    setBusy(true);setError('');
    try{
      const csrf=await fetch('/api/auth/csrf',{credentials:'include',cache:'no-store'});
      if(!csrf.ok)throw Error(message(csrf.status));
      const {token}=await csrf.json();
      const r=await fetch('/api/admin/exceptions/'+id+'/correct',{method:'POST',credentials:'include',cache:'no-store',headers:{'Content-Type':'application/json','X-Taxora-CSRF':token},body:JSON.stringify({revision:detail.revision,confirmed:true,kind:fields.kind,supplier:fields.supplier,documentDate:fields.date,month:fields.month,currency:fields.currency,grossAmount:gross,vatAmount:vat,category:fields.category,isTestDocument:fields.test,reason:fields.reason})});
      const result=await r.json().catch(()=>({}));
      if(!r.ok)throw Error(result.message??message(r.status));
      onCorrected(result.message);
    }catch(e){setError(e instanceof Error?e.message:'Rättningen misslyckades.');}
    finally{setBusy(false);}
  };
  return <section className="support-workbench" aria-label="Verkligt supportärende">
    <div className="support-controls support-navigation"><button type="button" disabled={busy} onClick={onBack}>Tillbaka till kön</button><button type="button" disabled={busy||!onPrevious} onClick={onPrevious}>Föregående</button><button type="button" disabled={busy||!onNext} onClick={onNext}>Nästa</button></div>
    {error&&<p role="alert" className="taxora-admin-error">{error}</p>}
    {!detail&&!error&&<p role="status">Hämtar ärendet…</p>}
    {detail&&fields&&<><div className="support-card"><h2>{detail.fileName}</h2><p>{detail.organization} · {detail.period?.slice(0,7)??'Okänd period'}</p><p className="support-warning">{[detail.analysisState==='failed'?'Dokumenttolkning misslyckades':'',detail.postingHintState==='failed'?'Konteringsförslag misslyckades':''].filter(Boolean).join(' / ')}</p></div>
      <div className="support-compare"><section className="support-card support-preview"><h3>Original</h3>
        {!open?<button type="button" onClick={()=>setOpen(true)}>Visa original</button>:<AgencyOriginalPreview url={'/api/admin/exceptions/'+id+'/original'} fileName={detail.fileName} onReady={setReady}/>}
      </section><section className="support-card"><h3>Tolkade uppgifter</h3>
        <form className="support-actions" onSubmit={e=>{e.preventDefault();void save();}}>
          <fieldset disabled={busy||!canCorrect}>
          <label>Dokumenttyp<select value={fields.kind} onChange={e=>edit('kind',e.target.value)}>{Object.entries(kinds).map(([v,l])=><option key={v} value={v}>{l}</option>)}</select></label>
          <label>Leverantör<input value={fields.supplier} maxLength={250} required onChange={e=>edit('supplier',e.target.value)}/></label>
          <label>Datum<input type="date" value={fields.date} required onChange={e=>{setFields(f=>f?{...f,date:e.target.value,month:e.target.value.slice(0,7)}:f);setConfirmed(false);}}/></label>
          <label>Period<input type="month" value={fields.month} required onChange={e=>edit('month',e.target.value)}/></label>
          <label>Valuta<input value={fields.currency} maxLength={3} required placeholder="SEK" onChange={e=>edit('currency',e.target.value.toUpperCase())}/></label>
          <label>Belopp<input inputMode="decimal" value={fields.gross} required onChange={e=>edit('gross',e.target.value)}/></label>
          <label>Moms enligt originalet<input inputMode="decimal" value={fields.vat} required onChange={e=>edit('vat',e.target.value)}/></label>
          <label>Kostnadstyp<select value={fields.category} required onChange={e=>edit('category',e.target.value)}><option value="">Välj kostnadstyp</option>{Object.entries(detail.categoryLabels).map(([v,l])=><option key={v} value={v}>{l}</option>)}</select></label>
          <label className="support-check"><input type="checkbox" checked={fields.test} disabled={hint(detail.postingHintsJson).isTestDocument===true} onChange={e=>edit('test',e.target.checked)}/> Fiktivt testunderlag</label>
          <label>Anteckning (valfri)<textarea maxLength={500} value={fields.reason} onChange={e=>edit('reason',e.target.value)}/></label>
          <label className="support-check"><input type="checkbox" checked={confirmed} disabled={!ready||!valid} onChange={e=>setConfirmed(e.target.checked)}/> Uppgifterna stämmer mot originalet</label>
          </fieldset>
          {canCorrect?<><button type="submit" className="support-primary" disabled={busy||!ready||!valid||!confirmed}>{busy?'Sparar…':'Spara rättning och gå vidare'}</button><small>Rättningen sparas i historiken. Underlaget är fortfarande ej granskat och inte bokfört. Betalning och avdragsgill moms bedöms separat.</small></>:<p>Du har läsbehörighet. Endast superadmin kan rätta underlaget.</p>}
        </form></section></div></>}
  </section>;
}
