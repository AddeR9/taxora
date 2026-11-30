import { forwardRef, useEffect, useImperativeHandle, useRef, useState } from 'react';
import { bankApi, workbookFile } from './bankApi';
import type { BankAccount,BankBatch,BankRow,ReviewInput,ManualDraft,BankInspection } from './bankApi';
import type { DraftDocument } from './AccountingDocuments';
import { bankCostView, outgoingTotal, searchBankRows } from './bankCostView';
import './bankWorkspace.css';

const categories:Record<string,string>={fuel:'Drivmedel',petrol:'Bensin',diesel:'Diesel',charging:'Elbilsladdning',car_wash:'Biltvätt',tyres:'Däck och däckbyte',service:'Service och reparation',parking:'Parkering',inspection:'Besiktning',vehicle_tax_or_fee:'Fordonsskatt / avgift',insurance:'Försäkring',financing:'Finansiering',telephony:'Telefoni',reporting_centre:'Redovisningscentral',other:'Övrigt'};
const money=(n:number)=>n.toLocaleString('sv-SE',{style:'currency',currency:'SEK'});
const suggest=(r:BankRow)=>({fuel_or_vehicle_purchase:'fuel',service_or_parts:'service'} as Record<string,string>)[r.suggestion.category||'']||(r.suggestion.category&&categories[r.suggestion.category]?r.suggestion.category:'');
const message=(e:unknown)=>e instanceof Error?e.message:'Något gick fel. Försök igen.';
const localDate=()=>new Date().toLocaleDateString('sv-SE');
function Category({value,onChange}:{value:string;onChange:(s:string)=>void}){
  return <select required value={value} onChange={e=>onChange(e.target.value)}><option value="">Välj kategori</option>{Object.entries(categories).map(([v,t])=><option key={v} value={v}>{t}</option>)}</select>;
}
function Transaction({row,busy,onSave}:{row:BankRow;busy:boolean;onSave:(r:ReviewInput)=>void}){
  const [decision,setDecision]=useState(row.review.decision==='unreviewed'?'':row.review.decision);
  const [category,setCategory]=useState(row.review.category||suggest(row));
  const [partial,setPartial]=useState(row.review.decision==='mixed'?String(row.review.businessAmount||''):'');
  const cost=decision==='business'||decision==='mixed';
  const amount=decision==='business'?-row.amount:decision==='mixed'?Number(partial.replace(',','.')):decision==='private'?0:null;
  return <form className="taxora-bank-row" onSubmit={e=>{e.preventDefault();onSave({transactionId:row.id,version:row.review.version,decision,category:cost?category:null,businessAmount:amount});}}>
    <div className="taxora-bank-rowhead"><div><strong>{row.description}</strong><small>{row.bookingDate}</small></div><strong>{money(row.amount)}</strong></div>
    {row.review.decision!=='unreviewed'&&<small className="taxora-bank-saved">Kontrollerad · {({business:'Företag',private:'Privat',mixed:'Både och',transfer:'Överföring',settlement:'Avräkning',other:'Övrigt'} as Record<string,string>)[row.review.decision]}</small>}
    {row.amount<0?<div className="taxora-bank-choices">{[['business','Företag'],['private','Privat'],['mixed','Både och']].map(([v,t])=><button type="button" className="taxora-bank-secondary" key={v} aria-pressed={decision===v} onClick={()=>setDecision(v)} disabled={busy}>{t}</button>)}</div>:null}
    <label>Typ av transaktion<select required value={decision} onChange={e=>setDecision(e.target.value)} disabled={busy}><option value="">Välj</option>{row.amount<0?<><option value="business">Företag</option><option value="private">Privat</option><option value="mixed">Både och</option></>:<option value="settlement">Avräkning / inbetalning att granska</option>}<option value="transfer">Överföring</option><option value="other">Övrigt – utred senare</option></select></label>
    {cost&&<label>Kategori<Category value={category} onChange={setCategory}/></label>}
    {decision==='mixed'&&<label>Företagets del (kr)<input required inputMode="decimal" value={partial} onChange={e=>setPartial(e.target.value)} /></label>}
    <div className="taxora-bank-choices"><button className="taxora-doc-primary" disabled={busy||!decision||(cost&&!category)||(decision==='mixed'&&(!amount||amount>=-row.amount))}>Spara kontroll</button>
    {row.review.decision!=='unreviewed'&&<button type="button" className="taxora-bank-secondary" disabled={busy} onClick={()=>onSave({transactionId:row.id,version:row.review.version,decision:'unreviewed',category:null,businessAmount:null})}>Återställ</button>}</div>
  </form>;
}
const groupNames:Record<string,string>={...categories,fuel_or_vehicle_purchase:'Drivmedel / fordonsköp',service_or_parts:'Service och reservdelar'};
function BankRowGroup({title,description,rows,busy,onSave,showAmount=true}:{title:string;description:string;rows:BankRow[];busy:boolean;onSave:(r:ReviewInput)=>void;showAmount?:boolean}){
  const [open,setOpen]=useState(false);
  const [query,setQuery]=useState('');
  const [limit,setLimit]=useState(25);
  const matching=searchBankRows(rows,query);
  return <section className="taxora-bank-group">
    <button type="button" className="taxora-bank-group-toggle" aria-expanded={open} onClick={()=>setOpen(!open)}>
      <span><strong>{title}</strong><small>{rows.length} transaktioner{showAmount?' · '+money(outgoingTotal(rows)):''}</small></span><span aria-hidden="true">{open?'−':'+'}</span>
    </button>
    <div hidden={!open} className="taxora-bank-group-content">
      <p>{description}</p>
      <label>Sök i gruppen<input type="search" value={query} placeholder="Handlare eller datum" onChange={e=>{setQuery(e.target.value);setLimit(25);}}/></label>
      {matching.length===0&&<p>Inga transaktioner matchar sökningen.</p>}
      {open&&matching.slice(0,limit).map(r=><Transaction key={r.id+':'+r.review.version} row={r} busy={busy} onSave={onSave}/>)}
      {matching.length>limit&&<button type="button" className="taxora-bank-secondary" onClick={()=>setLimit(n=>n+25)}>Visa fler ({matching.length-limit} kvar)</button>}
    </div>
  </section>;
}
export type BankWorkspaceHandle={openImport:(file?:File)=>void};
export const BankWorkspace=forwardRef<BankWorkspaceHandle,{documents:DraftDocument[]}>(function BankWorkspace({documents},ref){
  const [mode,setMode]=useState<'import'|'review'|'manual'|null>(null);
  const [accounts,setAccounts]=useState<BankAccount[]>([]);
  const [account,setAccount]=useState('');
  const [batches,setBatches]=useState<BankBatch[]>([]);
  const [batch,setBatch]=useState('');
  const [rows,setRows]=useState<BankRow[]>([]);
  const [drafts,setDrafts]=useState<ManualDraft[]>([]);
  const [busy,setBusy]=useState(false);
  const [error,setError]=useState('');
  const [notice,setNotice]=useState('');
  const [label,setLabel]=useState('');
  const [kind,setKind]=useState('business');
  const [start,setStart]=useState('');
  const [end,setEnd]=useState('');
  const [file,setFile]=useState<File|null>(null);
  const [inspection,setInspection]=useState<BankInspection|null>(null);
  const [confirmed,setConfirmed]=useState(false);
  const [draftId,setDraftId]=useState(()=>crypto.randomUUID());
  const [date,setDate]=useState(localDate);
  const [merchant,setMerchant]=useState('');
  const [amount,setAmount]=useState('');
  const [category,setCategory]=useState('');
  const [payment,setPayment]=useState('private');
  const [documentId,setDocumentId]=useState('');
  const [note,setNote]=useState('');
  const dialog=useRef<HTMLDialogElement>(null);
  useEffect(()=>{if(mode&&!dialog.current?.open)dialog.current?.showModal();},[mode]);
  const run=async(fn:()=>Promise<void>)=>{setBusy(true);setError('');setNotice('');try{await fn();}catch(e){setError(message(e));}finally{setBusy(false);}};
  const loadRows=async(id:string)=>{setBatch(id);setRows([]);if(id)setRows(await bankApi.transactions(id));};
  const loadBatches=async(id:string)=>{setAccount(id);setBatches([]);setBatch('');setRows([]);if(id){const list=await bankApi.batches(id);setBatches(list);if(list[0])await loadRows(list[0].id);}};
  const prepareFile=async(next:File|null)=>{
    setFile(next);setInspection(null);setConfirmed(false);setStart('');setEnd('');
    if(next&&workbookFile(next)){
      const result=await bankApi.inspectWorkbook(next);
      setInspection(result);setStart(result.periodStart);setEnd(result.periodEnd);
    }
  };
  const open=(next:'import'|'review'|'manual',initial?:File)=>{setMode(next);void run(async()=>{if(next==='manual'){setDrafts(await bankApi.drafts());return;}const list=await bankApi.accounts();setAccounts(list);await loadBatches(list.some(a=>a.id===account)?account:list[0]?.id||'');if(initial)await prepareFile(initial);});};
  useImperativeHandle(ref,()=>({openImport:(initial?:File)=>open('import',initial)}));
  const close=()=>{if(!busy){dialog.current?.close();setMode(null);}};
  const saveReview=(input:ReviewInput[])=>void run(async()=>{await bankApi.review(batch,input);setRows(await bankApi.transactions(batch));setNotice('Kontrollen har sparats.');});
  const costView=bankCostView(rows);
  const proposedCount=costView.groups.reduce((n,g)=>n+g.rows.length,0);
  const proposedAmount=costView.groups.reduce((n,g)=>n+Math.round(outgoingTotal(g.rows)*100),0)/100;
  const accountKind=accounts.find(a=>a.id===account)?.kind;
  return <section className="taxora-doc-upload taxora-bank-workspace" aria-labelledby="taxora-bank-title">
    <span className="portal-step">STEG 2</span><h2 id="taxora-bank-title">Kontrollera transaktioner</h2>
    <p>Taxora hittar sannolika taxiutgifter. Du bekräftar kostnader och kan lägga till undantag.</p>
    <button type="button" className="taxora-doc-primary taxora-bank-action" onClick={()=>open('review')}>Kontrollera transaktioner <span aria-hidden="true">›</span></button>
    <button type="button" className="taxora-bank-secondary taxora-bank-action" onClick={()=>open('manual')}>＋ Lägg till kostnad <span aria-hidden="true">›</span></button>
    <dialog ref={dialog} className="taxora-bank-dialog" aria-labelledby="taxora-bank-dialog-title" onCancel={e=>{e.preventDefault();close();}} onClose={()=>setMode(null)}>
      <div className="taxora-bank-dialog-inner">
        <div className="taxora-bank-rowhead"><h2 id="taxora-bank-dialog-title">{mode==='import'?'Importera kontoutdrag':mode==='manual'?'Lägg till kostnad':'Kontrollera transaktioner'}</h2><button className="taxora-bank-secondary" type="button" onClick={close} disabled={busy}>Stäng</button></div>
        {error&&<p role="alert" className="taxora-bank-error">{error}</p>}{notice&&<p role="status">{notice}</p>}{busy&&<p role="status">Hanterar uppgifter …</p>}
        {(mode==='import'||mode==='review')&&<label>Konto<select disabled={busy} value={account} onChange={e=>void run(()=>loadBatches(e.target.value))}><option value="">Välj konto</option>{accounts.map(a=><option key={a.id} value={a.id}>{a.label}</option>)}</select></label>}
        {mode==='import'&&<>
          <form onSubmit={e=>{e.preventDefault();void run(async()=>{const a=await bankApi.createAccount(label,kind);setAccounts(await bankApi.accounts());await loadBatches(a.id);setLabel('');});}}>
            <h3>Lägg till konto</h3><label>Kontots namn<input required maxLength={80} placeholder="T.ex. Företagskonto" value={label} onChange={e=>setLabel(e.target.value)}/></label>
            <label>Kontotyp<select value={kind} onChange={e=>setKind(e.target.value)}><option value="business">Företagskonto</option><option value="private">Privat konto</option><option value="mixed">Blandat konto</option></select></label>
            <button className="taxora-bank-secondary" disabled={busy}>Spara konto</button>
          </form>
          <form onSubmit={e=>{e.preventDefault();if(!file)return;void run(async()=>{const result=await bankApi.import(account,start,end,file);await loadBatches(account);await loadRows(result.id);setNotice(result.alreadyImported?'Kontoutdraget finns redan.':'Kontoutdraget har importerats.');setFile(null);setInspection(null);setConfirmed(false);setMode('review');});}}>
            <h3>Välj kontoutdrag</h3><p>Excel (Skandia) eller standardiserad CSV i SEK. Okända bankformat behöver godkännas innan import.</p>
            <label>Kontoutdrag<input type="file" accept=".xls,.xlsx,.csv" disabled={busy} onChange={e=>{const next=e.target.files?.[0]||null;void run(()=>prepareFile(next));}}/></label>
            {file&&<p><strong>{file.name}</strong></p>}{inspection&&<p role="status">Skandia · {inspection.rowCount} transaktioner · Saldorader kontrollerade</p>}
            <label>Period från<input type="date" required readOnly={!!inspection} value={start} onChange={e=>{setStart(e.target.value);setConfirmed(false);}}/></label><label>Period till<input type="date" required readOnly={!!inspection} value={end} onChange={e=>{setEnd(e.target.value);setConfirmed(false);}}/></label>
            <label className="taxora-bank-check"><input type="checkbox" checked={confirmed} onChange={e=>setConfirmed(e.target.checked)}/> Jag har valt rätt konto och hela perioden.</label>
            <button className="taxora-doc-primary" disabled={busy||!account||!file||file.size>(workbookFile(file)?2000000:1000000)||(workbookFile(file)&&!inspection)||!confirmed}>Importera</button>
          </form>
        </>}
        {mode==='review'&&<>
          {!accounts.length&&!busy&&<p>Du har inga importerade kontoutdrag ännu.</p>}
          <button type="button" className="taxora-bank-secondary" onClick={()=>open('import')} disabled={busy}>Importera kontoutdrag</button>
          <label>Period<select value={batch} disabled={busy} onChange={e=>void run(()=>loadRows(e.target.value))}><option value="">Välj period</option>{batches.map(b=><option key={b.id} value={b.id}>{b.periodStart} – {b.periodEnd} ({b.rowCount})</option>)}</select></label>
          {batch&&<div className="taxora-bank-review" key={batch}>
            <div className="taxora-bank-overview">
              <h3>Föreslagna företagskostnader</h3>
              <strong className="taxora-bank-total">{money(proposedAmount)}</strong>
              <small>{proposedCount} föreslagna av {rows.length} importerade transaktioner. Belopp före kontroll, inte bokförda kostnader.</small>
            </div>
            {costView.groups.length===0&&!busy&&<p>Inga nya typiska taxiutgifter hittades. Du kan leta efter andra kostnader nedan.</p>}
            {costView.groups.map(group=><BankRowGroup key={group.key} title={groupNames[group.key]||group.key} description="Kontrollera vilka köp som hör till företaget. Välj rätt kostnadskategori." rows={group.rows} busy={busy} onSave={v=>saveReview([v])}/>)}
            <h3>Övriga transaktioner</h3>
            <p>De visas inte bland kostnadsförslagen. Öppna grupperna om ett köp ska ingå i verksamheten.</p>
            {costView.other.length>0&&<BankRowGroup title="Andra utbetalningar" description="Okända eller blandade köp. Sök och bekräfta eventuella företagskostnader här i stället för att registrera dem igen." rows={costView.other} busy={busy} onSave={v=>saveReview([v])}/>}
            {costView.filtered.length>0&&<BankRowGroup title="Bortfiltrerade köp" description="Till exempel restauranger, livsmedel och nöjen. Dessa har inte markerats som privata automatiskt. Om ett köp gäller företaget, bekräfta det direkt här." rows={costView.filtered} busy={busy} onSave={v=>saveReview([v])}/>}
            {costView.credits.length>0&&<BankRowGroup title="Inbetalningar och återbetalningar" description="Bevaras för intäktsmatchning och bankavstämning. En inbetalning är inte automatiskt en försäljningsintäkt." rows={costView.credits} busy={busy} showAmount={false} onSave={v=>saveReview([v])}/>}
            {costView.reviewed.length>0&&<BankRowGroup title="Kontrollerade transaktioner" description="Sparade val kan ändras här. Kontroll innebär inte bokföring." rows={costView.reviewed} busy={busy} showAmount={false} onSave={v=>saveReview([v])}/>}
            <small>{costView.reviewed.length} av {rows.length} transaktioner har ett sparat kontrollval. Alla originalrader finns kvar; bankavstämning är en separat kontroll.{accountKind==='business'||accountKind==='mixed'?' Även privata köp och överföringar på kontot behöver hanteras vid avstämningen.':''}</small>
            <a href={'/api/bank-import/batches/'+encodeURIComponent(batch)+'/original'} download>Ladda ned original</a>
            <button type="button" className="taxora-bank-secondary" disabled={busy} onClick={()=>void run(()=>loadRows(batch))}>Uppdatera listan</button>
          </div>}

        </>}
        {mode==='manual'&&<>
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
        </>}
      </div>
    </dialog>
  </section>;
});
