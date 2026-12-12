import { useState } from 'react';
import { categoryNames } from '@/features/documents/documentAssessmentView';

export type CategoryCorrectionView = {
  category: string;
  allowedCategories: string[];
  isManuallyCorrected: boolean;
};

export function CategoryOverrideEditor({value,busy,onSave}:{value:CategoryCorrectionView;busy:boolean;onSave:(category:string)=>Promise<void>}) {
  const [category,setCategory]=useState(value.allowedCategories.includes(value.category)?value.category:'');
  const [pending,setPending]=useState(false);
  const [error,setError]=useState('');
  async function save(){
    if(busy||pending||!value.allowedCategories.includes(category)||category===value.category)return;
    setPending(true);setError('');
    try{await onSave(category);}
    catch(e){setError(e instanceof Error?e.message:'Kategorin kunde inte sparas.');}
    finally{setPending(false);}
  }
  return <div className="taxora-doc-edit">
    <label>Kostnadstyp<select value={category} disabled={busy||pending} onChange={e=>{setCategory(e.target.value);setError('');}}>
      {!value.allowedCategories.includes(value.category)&&<option value="">Välj kategori</option>}
      {value.allowedCategories.map(key=><option key={key} value={key}>{categoryNames[key]??key}</option>)}
    </select></label>
    {value.isManuallyCorrected&&<small>Ändrad av dig</small>}
    <button type="button" className="taxora-doc-primary" disabled={busy||pending||!value.allowedCategories.includes(category)||category===value.category} onClick={()=>void save()}>{pending?'Sparar …':'Spara kategori'}</button>
    {error&&<small role="alert">{error}</small>}
  </div>;
}
