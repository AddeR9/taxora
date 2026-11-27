import { useEffect, useState } from 'react';
import './support-workbench.css';

type Detail = {id:string;organization:string;fileName:string;contentType:string;kind:string;period:string|null;documentDate:string|null;supplier:string|null;currency:string|null;grossAmount:number|null;vatAmount:number|null;analysisState:string;postingHintState:string|null;revision:string};
const amount = (n:number|null,currency:string|null) => n===null ? 'Saknas' : n.toLocaleString('sv-SE',{minimumFractionDigits:2,maximumFractionDigits:2})+' '+(currency??'');
const message = (status:number) => status===401||status===403?'Adminsessionen har gått ut. Logga in på nytt.':status===404||status===409?'Ärendet är inte längre tillgängligt. Gå tillbaka och uppdatera listan.':status===415?'Originalets filtyp stöder inte förhandsvisning.':'Kunde inte hämta originalet eller uppgifterna.';
export function AdminExceptionDetail({id,onBack,onPrevious,onNext}:{id:string;onBack:()=>void;onPrevious?:()=>void;onNext?:()=>void}) {
  const [detail,setDetail]=useState<Detail|null>(null);
  const [open,setOpen]=useState(false);
  const [original,setOriginal]=useState<string|null>(null);
  const [error,setError]=useState('');
  const [zoom,setZoom]=useState(100);
  const [rotation,setRotation]=useState(0);
  useEffect(()=>{
    const controller=new AbortController();
    fetch('/api/admin/exceptions/'+id,{credentials:'include',cache:'no-store',signal:controller.signal})
      .then(async r=>{if(!r.ok)throw Error(message(r.status));const d=await r.json();if(!controller.signal.aborted)setDetail(d);})
      .catch(e=>{if(!controller.signal.aborted)setError(e.message);});
    return ()=>controller.abort();
  },[id]);
  useEffect(()=>{
    if(!open||!detail)return;
    const controller=new AbortController();
    let url:string|null=null;
    fetch('/api/admin/exceptions/'+id+'/original',{credentials:'include',cache:'no-store',signal:controller.signal})
      .then(async r=>{if(!r.ok)throw Error(message(r.status));const blob=await r.blob();if(controller.signal.aborted)return;
        if(!['application/pdf','image/jpeg','image/png','image/webp'].includes(blob.type)||blob.type!==detail.contentType)throw Error('Originalets filtyp stämmer inte.');
        url=URL.createObjectURL(blob);setOriginal(url);})
      .catch(e=>{if(!controller.signal.aborted)setError(e.message);});
    return ()=>{controller.abort();if(url)URL.revokeObjectURL(url);};
  },[id,open,detail]);
  return <section className="support-workbench" aria-label="Verkligt supportärende">
    <div className="support-controls support-navigation"><button type="button" onClick={onBack}>Tillbaka till kön</button><button type="button" disabled={!onPrevious} onClick={onPrevious}>Föregående</button><button type="button" disabled={!onNext} onClick={onNext}>Nästa</button></div>
    {error&&<p role="alert" className="taxora-admin-error">{error}</p>}
    {!detail&&!error&&<p role="status">Hämtar ärendet…</p>}
    {detail&&<><div className="support-card"><h2>{detail.fileName}</h2><p>{detail.organization} · {detail.period?.slice(0,7)??'Okänd period'}</p><p className="support-warning">{[detail.analysisState==='failed'?'Dokumenttolkning misslyckades':'',detail.postingHintState==='failed'?'Konteringsförslag misslyckades':''].filter(Boolean).join(' / ')}</p></div>
      <div className="support-compare"><section className="support-card support-preview"><h3>Original</h3>
        {!open?<button type="button" onClick={()=>setOpen(true)}>Visa original</button>:!original&&!error?<p role="status">Hämtar originalet…</p>:null}
        {original&&<>{detail.contentType==='application/pdf'?<iframe title="PDF-original" src={original} sandbox="" referrerPolicy="no-referrer" style={{width:'100%',height:480,border:0}}/>:<><div className="support-controls"><button type="button" disabled={zoom<=50} onClick={()=>setZoom(z=>z-25)}>−</button><span>{zoom} %</span><button type="button" disabled={zoom>=200} onClick={()=>setZoom(z=>z+25)}>+</button><button type="button" onClick={()=>setRotation(r=>(r+90)%360)}>Rotera</button><button type="button" onClick={()=>{setZoom(100);setRotation(0);}}>Återställ</button></div><div className="support-preview-scroll"><img alt="Kundens originalunderlag" src={original} style={{width:zoom+'%',maxWidth:'none',transform:'rotate('+rotation+'deg)',display:'block',margin:'auto'}}/></div></>}
        <p><a href={original} download={detail.fileName}>Ladda ner original</a></p></>}
      </section><section className="support-card"><h3>Tolkade uppgifter</h3><dl><dt>Dokumenttyp</dt><dd>{({receipt:'Kvitto',invoice:'Faktura',other:'Övrigt'} as Record<string,string>)[detail.kind]??detail.kind}</dd><dt>Leverantör</dt><dd>{detail.supplier??'Saknas'}</dd><dt>Datum</dt><dd>{detail.documentDate??'Saknas'}</dd><dt>Belopp</dt><dd>{amount(detail.grossAmount,detail.currency)}</dd><dt>Moms</dt><dd>{amount(detail.vatAmount,detail.currency)}</dd></dl><p>Granskningsläge: inga ändringar görs i kundens underlag.</p></section></div></>}
  </section>;
}
