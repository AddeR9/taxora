import { useState } from 'react';
import '@/features/admin/support-workbench.css';

export type PostingCategory={id:string;label:string;account:string;noVat:boolean};
type Line={description:string|null;amount:number|null;nature:string};
type Source={id:string;revision:string;kind:string;supplier:string|null;documentDate:string|null;period:string|null;grossAmount:number|null;vatAmount:number|null;category?:string;lines?:Line[]};
type Template='expense'|'loan';

const payments:[string,string][]=[['1930','Företagets bankkonto eller kort'],['2440','Obetald faktura, betalas senare'],['2018','Betald privat av företagaren'],['1910','Kontant']];
const loanAccounts:[string,string][]=[['2350','2350 Långfristigt lån (billån)'],['2410','2410 Kortfristigt lån']];
const accountNames:Record<string,string>={'2641':'Ingående moms','1930':'Företagskonto','2440':'Leverantörsskulder','2018':'Egen insättning','1910':'Kassa','2350':'Långfristiga skulder','2410':'Kortfristiga låneskulder','8410':'Räntekostnader','6991':'Övriga externa kostnader'};
const decimal=(s:string)=>/^\d{1,10}([.,]\d{1,2})?$/.test(s.trim())?Number(s.trim().replace(',','.')):null;
const text=(n:number|null|undefined)=>n==null?'':String(n);
const money=(n:number)=>n.toLocaleString('sv-SE',{minimumFractionDigits:2,maximumFractionDigits:2});
const cents=(n:number)=>Math.round(n*100);
const sum=(lines:Line[]|undefined,nature:string)=>lines?.filter(l=>l.nature===nature&&l.amount!=null).reduce((a,l)=>a+cents(l.amount!),0)??0;
const generalText=(s:string,max:number)=>s.trim().length<=max&&/^[\p{L} \-/&()]+$/u.test(s.trim())&&(s.match(/\p{L}/gu)?.length??0)>=3;

export function ManualPostingForm({source,categories,endpoint,learnMode,onDone}:{source:Source;categories:PostingCategory[];endpoint:string;learnMode:'save'|'suggest'|null;onDone:(message:string)=>void}){
  const learnEnabled=learnMode!==null;
  const isLoan=!!source.lines?.some(l=>l.nature==='loan_principal');
  const known=categories.find(c=>c.id===source.category);
  const [template,setTemplate]=useState<Template>(isLoan?'loan':'expense');
  const [kind,setKind]=useState(source.kind==='receipt'?'receipt':'invoice');
  const [supplier,setSupplier]=useState(source.supplier??'');
  const [date,setDate]=useState(source.documentDate??'');
  const [month,setMonth]=useState(source.period?.slice(0,7)??source.documentDate?.slice(0,7)??'');
  const [gross,setGross]=useState(text(source.grossAmount));
  const [vat,setVat]=useState(text(source.vatAmount??(known?.noVat||isLoan?0:null)));
  const [category,setCategory]=useState(known?.id??'');
  const [deduct,setDeduct]=useState(!known?.noVat);
  const [payment,setPayment]=useState('');
  const [paidOn,setPaidOn]=useState(source.kind==='receipt'?source.documentDate??'':'');
  const [loanAccount,setLoanAccount]=useState('2350');
  const [principal,setPrincipal]=useState(isLoan?text(sum(source.lines,'loan_principal')/100):'');
  const [interest,setInterest]=useState(isLoan?text(sum(source.lines,'interest')/100):'0');
  const [fees,setFees]=useState(isLoan?text((sum(source.lines,'fee')+sum(source.lines,'rounding'))/100):'0');
  const [learn,setLearn]=useState(learnEnabled);
  const [label,setLabel]=useState(known?.label??'');
  const [phrase,setPhrase]=useState(known?.label??'');
  const [reason,setReason]=useState('');
  const [confirmed,setConfirmed]=useState(false);
  const [busy,setBusy]=useState(false);
  const [error,setError]=useState('');
  const change=<T,>(set:(v:T)=>void)=>(v:T)=>{set(v);setConfirmed(false);};

  const chosen=categories.find(c=>c.id===category);
  const g=decimal(gross),v=decimal(vat),p=decimal(principal),i=decimal(interest),f=decimal(fees);
  const deductible=template==='expense'&&deduct&&!chosen?.noVat&&v!==null?v:0;
  // Same lines the server builds; shown so admin sees exactly what is saved.
  const lines:{account:string;name:string;debit:number;credit:number}[]=[];
  let problem='';
  if(g===null||v===null||g<=0||v>g)problem='Ange belopp och moms enligt originalet.';
  else if(!payment)problem='Välj hur underlaget betalades.';
  else if(template==='expense'){
    if(!chosen)problem='Välj kostnadstyp.';
    else if(chosen.noVat&&v!==0)problem=chosen.label+' har ingen moms. Ange moms 0.';
    else{lines.push({account:chosen.account,name:chosen.label,debit:(cents(g)-cents(deductible))/100,credit:0});if(deductible>0)lines.push({account:'2641',name:accountNames['2641'],debit:deductible,credit:0});}
  }else{
    if(v!==0)problem='Lån har ingen moms. Ange moms 0.';
    else if(p===null||i===null||f===null||p<=0)problem='Ange amortering, ränta och avgift.';
    else if(cents(p)+cents(i)+cents(f)!==cents(g))problem='Amortering, ränta och avgift måste bli '+money(g)+' kr.';
    else{lines.push({account:loanAccount,name:accountNames[loanAccount],debit:p,credit:0});if(i>0)lines.push({account:'8410',name:accountNames['8410'],debit:i,credit:0});if(f>0)lines.push({account:'6991',name:accountNames['6991'],debit:f,credit:0});}
  }
  if(!problem&&g!==null)lines.push({account:payment,name:accountNames[payment]??payment,debit:0,credit:g});
  const learning=learn&&learnEnabled&&template==='expense';
  if(!problem&&learning&&(!generalText(label,64)||!generalText(phrase,90)))problem='Benämning och sökfras får bara innehålla bokstäver.';
  if(!problem&&(!supplier.trim()||!date||!month))problem='Fyll i leverantör, datum och period.';

  async function save(){
    if(problem||!confirmed||busy)return;
    setBusy(true);setError('');
    try{
      const csrf=await fetch('/api/auth/csrf',{credentials:'include',cache:'no-store'});
      if(!csrf.ok)throw Error('Sessionen behöver förnyas.');
      const {token}=await csrf.json();
      const r=await fetch(endpoint,{method:'POST',credentials:'include',cache:'no-store',headers:{'Content-Type':'application/json','X-Taxora-CSRF':token},
        body:JSON.stringify({revision:source.revision,confirmed:true,kind,supplier:supplier.trim(),documentDate:date,month,grossAmount:g,vatAmount:v,template,
          category:template==='expense'?category:null,deductVat:deductible>0,paymentAccount:payment,
          loanAccount:template==='loan'?loanAccount:null,principal:template==='loan'?p:null,interest:template==='loan'?i:null,fees:template==='loan'?f:null,
          reason:reason.trim()||null,paymentDate:payment&&payment!=='2440'&&paidOn?paidOn:null,learn:learning?{label:label.trim(),phrase:phrase.trim()}:null})});
      const result=await r.json().catch(()=>({}));
      if(!r.ok)throw Error(result.message??'Konteringen kunde inte sparas. Uppdatera och försök igen.');
      onDone(result.message);
    }catch(e){setError(e instanceof Error?e.message:'Konteringen kunde inte sparas.');}
    finally{setBusy(false);}
  }

  return <section className="support-card manual-posting" aria-label="Kontera manuellt">
    <h3>Kontera och gör klart</h3>
    <p>Underlaget blir klart direkt och kunden får en notis. Kontrollera mot originalet.</p>
    {error&&<p role="alert" className="taxora-admin-error">{error}</p>}
    <form className="support-actions" onSubmit={e=>{e.preventDefault();void save();}}>
      <fieldset disabled={busy}>
        <div className="manual-posting-templates" role="radiogroup" aria-label="Typ">
          <label className="support-check"><input type="radio" name="mp-template" checked={template==='expense'} onChange={()=>{change(setTemplate)('expense');}}/> Kostnad (t.ex. trängselskatt, drivmedel)</label>
          <label className="support-check"><input type="radio" name="mp-template" checked={template==='loan'} onChange={()=>{change(setTemplate)('loan');setVat('0');}}/> Billån (amortering och ränta)</label>
        </div>
        <label>Dokumenttyp<select value={kind} onChange={e=>change(setKind)(e.target.value)}><option value="invoice">Faktura</option><option value="receipt">Kvitto</option></select></label>
        <label>Leverantör<input value={supplier} maxLength={250} onChange={e=>change(setSupplier)(e.target.value)}/></label>
        <label>Datum<input type="date" value={date} onChange={e=>{change(setDate)(e.target.value);if(e.target.value)setMonth(e.target.value.slice(0,7));}}/></label>
        <label>Period<input type="month" value={month} onChange={e=>change(setMonth)(e.target.value)}/></label>
        <label>Totalbelopp (kr)<input inputMode="decimal" value={gross} onChange={e=>change(setGross)(e.target.value)}/></label>
        <label>Moms enligt originalet (kr)<input inputMode="decimal" value={vat} onChange={e=>change(setVat)(e.target.value)}/></label>
        {template==='expense'?<>
          <label>Kostnadstyp<select value={category} onChange={e=>{const c=categories.find(x=>x.id===e.target.value);change(setCategory)(e.target.value);if(c){setLabel(c.label);setPhrase(c.label);setDeduct(!c.noVat);if(c.noVat)setVat('0');}}}><option value="">Välj kostnadstyp</option>{categories.map(c=><option key={c.id} value={c.id}>{c.label} · {c.account}</option>)}</select></label>
          {chosen&&!chosen.noVat&&<label className="support-check"><input type="checkbox" checked={deduct} onChange={e=>change(setDeduct)(e.target.checked)}/> Dra av momsen</label>}
          {chosen?.noVat&&<small>{chosen.label} har ingen moms.</small>}
        </>:<>
          <label>Lånekonto<select value={loanAccount} onChange={e=>change(setLoanAccount)(e.target.value)}>{loanAccounts.map(([v,l])=><option key={v} value={v}>{l}</option>)}</select></label>
          <label>Amortering (kr)<input inputMode="decimal" value={principal} onChange={e=>change(setPrincipal)(e.target.value)}/></label>
          <label>Ränta (kr)<input inputMode="decimal" value={interest} onChange={e=>change(setInterest)(e.target.value)}/></label>
          <label>Avgifter (kr)<input inputMode="decimal" value={fees} onChange={e=>change(setFees)(e.target.value)}/></label>
          {isLoan&&<small>Förifyllt från fakturaraderna. Kontrollera mot originalet.</small>}
        </>}
        <label>Hur betalades det?<select value={payment} onChange={e=>change(setPayment)(e.target.value)}><option value="">Välj</option>{payments.map(([v,l])=><option key={v} value={v}>{l}</option>)}</select></label>
        {payment&&payment!=='2440'&&<label>Betaldatum<input type="date" value={paidOn} max={new Date().toISOString().slice(0,10)} onChange={e=>change(setPaidOn)(e.target.value)}/><small>{paidOn?'Verifikationen får detta datum (kontantmetoden).':'Lämna tomt om det inte är betalt än. Då bokförs det när betalningen är känd.'}</small></label>}
        {payment==='2440'&&<small>Bokförs när fakturan är betald.</small>}
        {lines.length>0&&<div className="taxora-admin-scroll"><table><thead><tr><th>Konto</th><th>Debet</th><th>Kredit</th></tr></thead><tbody>{lines.map((l,n)=><tr key={n}><td>{l.account} {l.name}</td><td>{l.debit?money(l.debit):''}</td><td>{l.credit?money(l.credit):''}</td></tr>)}</tbody></table></div>}
        {learnEnabled&&template==='expense'&&<fieldset className="support-learn"><legend>Kunskapsdatabasen</legend>
          <label className="support-check"><input type="checkbox" checked={learn} onChange={e=>change(setLearn)(e.target.checked)}/> {learnMode==='suggest'?'Föreslå som regel till Taxora så att liknande underlag känns igen':'Spara som regel så att Taxora känner igen liknande underlag'}</label>
          {learn&&<>
            <label>Benämning<input value={label} maxLength={64} onChange={e=>change(setLabel)(e.target.value)}/></label>
            <label>Sökfras<input value={phrase} maxLength={90} placeholder="Trängselskatt" onChange={e=>change(setPhrase)(e.target.value)}/><small>Allmän beskrivning av köpet. Inga namn, nummer eller adresser. Gäller alla företag, inga kunduppgifter delas.{learnMode==='suggest'?' Taxora granskar förslaget innan det börjar användas.':''}</small></label>
          </>}
        </fieldset>}
        {template==='loan'&&<small>Lån sparas inte som regel ännu.</small>}
        <label>Anteckning (valfri)<input maxLength={500} value={reason} onChange={e=>change(setReason)(e.target.value)}/></label>
        {problem&&<p className="support-warning">{problem}</p>}
        <label className="support-check"><input type="checkbox" checked={confirmed} disabled={!!problem} onChange={e=>setConfirmed(e.target.checked)}/> Konteringen stämmer mot originalet</label>
      </fieldset>
      <button type="submit" className="support-primary" disabled={busy||!!problem||!confirmed}>{busy?'Sparar…':'Kontera, gör klart och meddela kunden'}</button>
    </form>
  </section>;
}
