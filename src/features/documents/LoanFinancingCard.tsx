import { DocumentReviewAction } from '@/features/documents/DocumentReviewAction';
import { useEffect,useState } from 'react';
import type { DraftDocument } from '@/features/documents/AccountingDocuments';
import { getLoanMatch } from '@/features/documents/accountingDocumentsApi';
import type { FinancingView, LoanMatch } from '@/features/documents/accountingDocumentsApi';
import { formatDocumentAmount } from '@/features/documents/costSummary';

export function LoanFinancingCard({doc,busy,onConfirm}:{doc:DraftDocument;busy:boolean;onConfirm:(id:string,revision:string,registerLoan?:boolean,registerVehicle?:boolean,existingLoanId?:string,existingLoanRevision?:string)=>Promise<{revision:string;financing:FinancingView}>}){
  const [open,setOpen]=useState(false);
  const [registerVehicle,setRegisterVehicle]=useState(true);
  const [register,setRegister]=useState(true);
  const [checked,setChecked]=useState(false);
  const [pending,setPending]=useState(false);
  const [error,setError]=useState('');
  const [match,setMatch]=useState<LoanMatch|null>(null);
  const [matchError,setMatchError]=useState('');
  const [attempt,setAttempt]=useState(0);
  const [link,setLink]=useState(true);
  const financing=doc.financing;
  const needsMatch=!!financing?.proposal&&!financing.loanId;
  useEffect(()=>{
    if(!open||!needsMatch)return;
    let active=true;
    setMatch(null);setMatchError('');setChecked(false);setLink(true);setRegister(true);
    getLoanMatch(doc.id).then(result=>{
      if(!active)return;
      if(result.revision!==doc.revision){setMatchError('Underlaget har ändrats. Ladda om sidan.');return;}
      setMatch(result.match);
    }).catch(()=>{if(active)setMatchError('Låneförslaget kunde inte hämtas. Försök igen.');});
    return()=>{active=false;};
  },[open,needsMatch,doc.id,doc.revision,attempt]);
  if(!financing)return null;
  const b=financing.breakdown, money=(n:number)=>formatDocumentAmount(n,'SEK');
  const proposal=financing.proposal;
  const canRegister=needsMatch&&match?.state==='new';
  const candidate=needsMatch&&match?.state==='match'?match.candidate:null;
  const canLink=!!candidate&&link;
  const matching=needsMatch&&!match&&!matchError;
  async function save(){
    if(!doc.revision||!checked||busy||pending||matching)return;
    setPending(true);setError('');
    try{await onConfirm(doc.id,doc.revision,canRegister&&register,canRegister&&register&&registerVehicle&&!!proposal?.vehicleRegistration,canLink?candidate?.id:undefined,canLink?candidate?.revision:undefined);setOpen(false);}
    catch(e){setError(e instanceof Error?e.message:'Bekräftelsen kunde inte sparas. Uppdatera sidan och försök igen.');}
    finally{setPending(false);}
  }
  return <div className="taxora-expense-preview taxora-financing">
    <div className="taxora-allocation-summary taxora-financing-overview">
      <div className="taxora-allocation-summary-info">
        <span className={'taxora-allocation-status'+(financing.confirmed?' is-confirmed':' is-pending')}>{financing.confirmed?'Bekräftad låneavi':'Behöver kontrolleras'}</span>
        <div className="taxora-financing-summary"><span>Amortering <strong>{money(b.principal)}</strong></span><span>Ränta och avgifter <strong>{money(b.costAmount)}</strong></span></div>
        <small className="taxora-allocation-summary-hint">{financing.confirmed?'Ej bokförd eller avstämd.':'Bekräfta att lånet tillhör företaget.'}</small>
      </div>
      <DocumentReviewAction open={open} disabled={busy||pending} primary={!financing.confirmed} onToggle={()=>setOpen(!open)} label={financing.confirmed?'Visa låneavi':'Kontrollera låneavi'}>
        <div className="taxora-expense-panel">
      <strong>Fördelning av låneavin</strong>
      <dl className="taxora-loan-breakdown"><div><dt>Amortering <small>(minskar skulden)</small></dt><dd>{money(b.principal)}</dd></div><div><dt>Ränta</dt><dd>{money(b.interest)}</dd></div><div><dt>Avgifter</dt><dd>{money(b.fees)}</dd></div><div><dt>Avrundning</dt><dd>{money(b.rounding)}</dd></div><div><dt>Totalt</dt><dd>{money(b.total)}</dd></div></dl>
      <a className="taxora-original-action" href={'/api/accounting-documents/'+encodeURIComponent(doc.id)+'/original'} target="_blank" rel="noreferrer"><svg width="16" height="16" viewBox="0 0 20 20" fill="none" stroke="currentColor" strokeWidth="1.6" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d="M5 2h7l4 4v12H5zM12 2v5h4M8 11h5M8 14h5"/></svg> Visa originalunderlag</a>
      {proposal&&<div className="taxora-expense-panel taxora-loan-contract">
        <strong>{financing.loanId?'Registrerat lån':'Finansieringsavtal'}</strong>
        <dl><div><dt>Långivare</dt><dd>{proposal.lender}</dd></div><div><dt>Avtal</dt><dd>…{proposal.referenceSuffix}</dd></div>
        {proposal.vehicleModel&&<div><dt>Fordon</dt><dd>{proposal.vehicleModel}</dd></div>}
        {proposal.vehicleRegistration&&<div><dt>Registreringsnummer</dt><dd>{proposal.vehicleRegistration}</dd></div>}
        {proposal.reportedBalance!=null&&<div className="taxora-loan-balance"><dt>Kapitalskuld enligt avin</dt><dd>{money(proposal.reportedBalance)}</dd></div>}</dl>
        {proposal.reportedBalance!=null&&<small className="taxora-loan-balance-note">{proposal.balanceBasis==='after_payment'?'Enligt avin efter betalning.':proposal.balanceBasis==='before_payment'?'Enligt avin före betalning.':'Tidpunkt för skuldbeloppet är inte fastställd.'} Inte ett avstämt saldo.</small>}
        {matching&&<small role="status">Söker efter befintligt lån …</small>}
        {matchError&&<div role="alert"><small>{matchError}</small><button type="button" className="taxora-doc-link" disabled={busy||pending} onClick={()=>setAttempt(n=>n+1)}>Försök igen</button></div>}
        {match?.state==='review'&&needsMatch&&<small>Ett möjligt lån finns, men uppgifterna räcker inte för en säker koppling. Bekräfta endast avin tills avtalet har kontrollerats.</small>}
        {candidate&&<div className="taxora-financing-match">
          <strong>Möjligt befintligt lån: {candidate.label}</strong>
          <small>{candidate.lender} · Avtal …{candidate.referenceSuffix}{candidate.vehicleRegistration?' · '+candidate.vehicleRegistration:''}</small>
          <label className="taxora-expense-confirm"><input type="checkbox" checked={link} disabled={busy||pending} onChange={e=>{setLink(e.target.checked);setChecked(false);}}/>Koppla till detta lån. Jag har jämfört hela avtalsnumret med originalet.</label>
        </div>}
        {canRegister&&<label className="taxora-expense-confirm"><input type="checkbox" checked={register} disabled={busy||pending} onChange={e=>{setRegister(e.target.checked);setChecked(false);}}/><span>Registrera företagslånet <small>· Avtal …{proposal.referenceSuffix}</small></span></label>}
        {canRegister&&register&&proposal.vehicleRegistration&&<label className="taxora-expense-confirm"><input type="checkbox" checked={registerVehicle} disabled={busy||pending} onChange={e=>{setRegisterVehicle(e.target.checked);setChecked(false);}}/><span>Koppla {proposal.vehicleRegistration} till lånet <small>(registrera fordonet vid behov)</small></span></label>}
      </div>}
      {financing.confirmed&&!(canRegister&&register)&&!canLink?<small role="status">Bekräftad fördelning · ej bokförd eller avstämd mot betalning.</small>:<>
        <label className="taxora-expense-confirm"><input type="checkbox" checked={checked} disabled={busy||pending} onChange={e=>setChecked(e.target.checked)}/>Jag har kontrollerat originalet. Lånet och samtliga avgifter tillhör företaget, beloppen stämmer och det finns ingen moms att dra av.</label>
        <button type="button" className="taxora-doc-primary taxora-doc-confirm" disabled={!checked||!doc.revision||busy||pending||matching} onClick={()=>void save()}>{pending?'Sparar …':canLink?'Bekräfta och koppla till lån':canRegister&&register?'Bekräfta och registrera lån':'Bekräfta låneavi'}</button>
        <small>Bekräfta inte om lånet är privat, blandat eller om avgifter eller moms är osäkra. Ingen kontering eller betalning görs här.</small>
      </>}
      {error&&<p role="alert">{error}</p>}
        </div>
      </DocumentReviewAction>
    </div>
  </div>;
}
