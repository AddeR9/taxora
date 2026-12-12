import {bankIdentities,bankIdentity} from './bankIdentity';
import {TaxoraIcon} from './TaxoraIcon';
import './taxoraIcons.css';

// Local typographic source badges, not official bank logos. No remote image requests.
export function BankSourceIcon({bank,size=24}:{bank?:string|null;size?:number}) {
  const identity=bankIdentities[bankIdentity(bank)];
  return <span className="taxora-bank-source-icon" role="img" aria-label={identity.name} title={identity.name}
    style={{width:size,height:size,color:identity.color,background:identity.background}}>
    {identity.mark?<span style={{fontSize:size*(identity.mark.length>2?.31:.48)}} aria-hidden="true">{identity.mark}</span>:<TaxoraIcon name="bank" size={Math.round(size*.72)}/>}
  </span>;
}
export function BankMatchIcon({bank,state}:{bank?:string|null;state:'linked'|'suggested'|'unlinked'|'stale'}) {
  const label=state==='linked'?'Matchad':state==='suggested'?'Möjlig matchning':state==='stale'?'Kontrollera koppling':'Ingen bankkoppling';
  return <span className={'taxora-bank-match-icon taxora-bank-match-icon-'+state}>
    <BankSourceIcon bank={bank}/><TaxoraIcon name={state==='unlinked'?'unlinked':'match'} size={18}/><TaxoraIcon name="document" size={20}/>
    <span>{label}</span>
  </span>;
}
