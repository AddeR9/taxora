// Presentation-only catalog. A bank badge does not imply an enabled import adapter.
// Use an explicit trusted source code, never a filename or merchant description.
export const bankIdentities = {
  skandia:{name:'Skandia',mark:'S',color:'#006c57',background:'#e4f3ed'},
  swedbank:{name:'Swedbank',mark:'SW',color:'#a64b00',background:'#fff0df'},
  sparbankerna:{name:'Sparbankerna',mark:'SP',color:'#a64b00',background:'#fff0df'},
  nordea:{name:'Nordea',mark:'N',color:'#0000a0',background:'#e9edff'},
  seb:{name:'SEB',mark:'SEB',color:'#246600',background:'#e8f4dc'},
  handelsbanken:{name:'Handelsbanken',mark:'HB',color:'#00549e',background:'#e8f0fa'},
  lansforsakringar:{name:'Länsförsäkringar',mark:'LF',color:'#a92735',background:'#fcecef'},
  danskebank:{name:'Danske Bank',mark:'DB',color:'#003d71',background:'#e6eff8'},
  icabanken:{name:'ICA Banken',mark:'ICA',color:'#b51c27',background:'#fdebec'},
  alandsbanken:{name:'Ålandsbanken',mark:'ÅB',color:'#315c3f',background:'#e8f2e9'},
  sparbankensyd:{name:'Sparbanken Syd',mark:'Syd',color:'#a64b00',background:'#fff0df'},
  forex:{name:'FOREX',mark:'FX',color:'#312600',background:'#fff4c4'},
  northmill:{name:'Northmill',mark:'NM',color:'#315b4f',background:'#e6f3ef'},
  marginalen:{name:'Marginalen Bank',mark:'M',color:'#384d67',background:'#e9eef5'},
  resurs:{name:'Resurs Bank',mark:'R',color:'#62529a',background:'#f0ebfa'},
  revolut:{name:'Revolut',mark:'R',color:'#20242d',background:'#e9ebef'},
  dnb:{name:'DNB',mark:'DNB',color:'#006b65',background:'#e1f3f1'},
  ekobanken:{name:'Ekobanken',mark:'E',color:'#38633e',background:'#eaf4e9'},
  lunar:{name:'Lunar',mark:'L',color:'#33313d',background:'#ecebf1'},
  unknown:{name:'Bank',mark:'',color:'#42546b',background:'#eef1f5'}
} as const;
export type BankIdentity = keyof typeof bankIdentities;
export function bankIdentity(code?:string|null): BankIdentity {
  return code && Object.prototype.hasOwnProperty.call(bankIdentities,code) ? code as BankIdentity : 'unknown';
}
// Only approved parser formats are mapped. Add a mapping when the adapter is approved.
export function bankFromWorkbookFormat(format?:string|null): BankIdentity {
  return format==='skandia-v1'?'skandia':'unknown';
}

// Exact reviewed or explicitly labelled institute names; presentation only.
export function bankFromInstitute(name?:string|null): BankIdentity {
  if(!name)return 'unknown';
  const aliases: Record<string,BankIdentity> = {
    'skandiabanken':'skandia','länsförsäkringar bank':'lansforsakringar',
    'resurs bank ab':'resurs','dnb bank asa, filial sverige':'dnb',
    'dnb bank':'dnb','northmill ab':'northmill','lunar bank':'lunar',
    'revolut bank uab':'revolut'
  };
  const normalized=name.trim().toLowerCase();
  if(Object.prototype.hasOwnProperty.call(aliases,normalized))return aliases[normalized];
  return (Object.keys(bankIdentities) as BankIdentity[]).find(k=>k!=='unknown'&&bankIdentities[k].name.toLowerCase()===normalized)??'unknown';
}
