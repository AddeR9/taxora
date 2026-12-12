import skandia from '@/shared/assets/banks/skandia.png';
import swedbank from '@/shared/assets/banks/swedbank.png';
import sparbankerna from '@/shared/assets/banks/sparbankerna.png';
import nordea from '@/shared/assets/banks/nordea.png';
import seb from '@/shared/assets/banks/seb.png';
import handelsbanken from '@/shared/assets/banks/handelsbanken.png';
import lansforsakringar from '@/shared/assets/banks/lansforsakringar.png';
import danskebank from '@/shared/assets/banks/danskebank.png';
import icabanken from '@/shared/assets/banks/icabanken.png';
import alandsbanken from '@/shared/assets/banks/alandsbanken.png';
import sparbankensyd from '@/shared/assets/banks/sparbankensyd.png';
import forex from '@/shared/assets/banks/forex.png';
import northmill from '@/shared/assets/banks/northmill.png';
import marginalen from '@/shared/assets/banks/marginalen.png';
import resurs from '@/shared/assets/banks/resurs.png';
import dnb from '@/shared/assets/banks/dnb.svg';
import ekobanken from '@/shared/assets/banks/ekobanken.png';
import lunar from '@/shared/assets/banks/lunar.png';
import revolut from '@/shared/assets/banks/revolut.png';
import {useState} from 'react';
import type {BankIdentity} from './bankIdentity';
import {bankIdentities,bankIdentity} from './bankIdentity';
import {CostCategoryIcon,TaxoraIcon} from './TaxoraIcon';
import './taxoraIcons.css';

// All known source identities have a bundled local image. No remote image requests.
const artwork: Record<Exclude<BankIdentity,'unknown'>,string> = {skandia,swedbank,sparbankerna,nordea,seb,handelsbanken,lansforsakringar,danskebank,icabanken,alandsbanken,sparbankensyd,forex,northmill,marginalen,resurs,dnb,ekobanken,lunar,revolut};
export function BankSourceIcon({bank,size=24}:{bank?:string|null;size?:number}) {
  const key=bankIdentity(bank);
  const identity=bankIdentities[key];
  const src=key==='unknown'?undefined:artwork[key];
  const [failedSource,setFailedSource]=useState<string|undefined>();
  const showImage=!!src&&failedSource!==src;
  return <span className="taxora-bank-source-icon" role="img" aria-label={identity.name} title={identity.name}
    style={{width:size,height:size,color:identity.color,background:showImage?'transparent':identity.background}}>
    {showImage?<img src={src} alt="" aria-hidden="true" onError={()=>setFailedSource(src)}/>:identity.mark?<span style={{fontSize:size*(identity.mark.length>2?.31:.48)}} aria-hidden="true">{identity.mark}</span>:<TaxoraIcon name="bank" size={Math.round(size*.72)}/>}
  </span>;
}
export function BankMatchIcon({bank,state,category,subtitle}:{bank?:string|null;state:'linked'|'suggested'|'unlinked'|'stale';category?:string|null;subtitle?:string}) {
  const label=state==='linked'?'Matchad':state==='suggested'?'Möjlig matchning':state==='stale'?'Kontrollera koppling':'Ingen bankkoppling';
  return <span className={'taxora-bank-match-icon taxora-bank-match-icon-'+state}>
    <BankSourceIcon bank={bank}/><TaxoraIcon name={state==='unlinked'?'unlinked':'match'} size={18}/>{category?<CostCategoryIcon category={category}/>:<TaxoraIcon name="document" size={20}/>} 
    <span className="taxora-bank-match-text">{label}{subtitle&&<small>{subtitle}</small>}</span>
  </span>;
}
