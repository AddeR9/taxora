import { useEffect, useRef, useState } from 'react';
import { AgencyPdfPreview } from '@/features/agency-portal/AgencyPdfPreview';

// Only inert raster formats and PDF are previewed. Never inject uploaded HTML or SVG.
async function previewType(blob:Blob):Promise<string|null>{
  const b=new Uint8Array(await blob.slice(0,16).arrayBuffer());
  const starts=(s:number[])=>s.every((v,i)=>b[i]===v);
  if(starts([0xff,0xd8,0xff]))return 'image/jpeg';
  if(starts([0x89,0x50,0x4e,0x47,0x0d,0x0a,0x1a,0x0a]))return 'image/png';
  if(starts([0x25,0x50,0x44,0x46,0x2d]))return 'application/pdf';
  if(starts([0x52,0x49,0x46,0x46])&&b[8]===0x57&&b[9]===0x45&&b[10]===0x42&&b[11]===0x50)return 'image/webp';
  return null;
}
type Preview={type:'pdf';blob:Blob}|{type:'image';url:string};
export function AgencyOriginalPreview({url,fileName,onReady}:{url:string;fileName:string;onReady?:(ready:boolean)=>void}){
  const [preview,setPreview]=useState<Preview|null>(null);
  const [error,setError]=useState('');
  const [loading,setLoading]=useState(true);
  const [zoom,setZoom]=useState(1);
  const [rotation,setRotation]=useState(0);
  const [dimensions,setDimensions]=useState({width:0,height:0});
  const [viewport,setViewport]=useState(350);
  const [attempt,setAttempt]=useState(0);
  const stage=useRef<HTMLDivElement>(null);
  useEffect(()=>{
    let live=true;let objectUrl:string|undefined;
    const abort=new AbortController();
    onReady?.(false);setPreview(null);setError('');setLoading(true);setZoom(1);setRotation(0);setDimensions({width:0,height:0});
    void (async()=>{
      try{
        const response=await fetch(url,{credentials:'include',cache:'no-store',signal:abort.signal,redirect:'error'});
        if(!response.ok)throw Error('Originalet kunde inte hämtas ('+response.status+').');
        const blob=await response.blob();
        if(!live)return;
        const type=await previewType(blob);
        if(!live)return;
        if(!type){setError('Det här filformatet kan inte förhandsvisas. Ladda ned originalet för kontroll.');return;}
        if(type==='application/pdf'){setPreview({type:'pdf',blob});onReady?.(true);return;}
        objectUrl=URL.createObjectURL(new Blob([blob],{type}));
        setPreview({type:'image',url:objectUrl});
      }catch(e){if(live)setError(e instanceof Error?e.message:'Originalet kunde inte visas.');}
      finally{if(live)setLoading(false);}
    })();
    return()=>{live=false;abort.abort();if(objectUrl)URL.revokeObjectURL(objectUrl);};
  },[url,attempt,onReady]);
  useEffect(()=>{
    const node=stage.current;if(!node)return;
    const update=()=>setViewport(Math.max(100,node.clientWidth-24));
    update();
    const observer=new ResizeObserver(update);observer.observe(node);
    return()=>observer.disconnect();
  },[preview]);
  const isImage=preview?.type==='image';
  const swapped=rotation%180!==0;
  const fit=dimensions.width?Math.min(1,viewport/(swapped?dimensions.height:dimensions.width)):1;
  const w=dimensions.width*fit*zoom,h=dimensions.height*fit*zoom;
  return <section className="agency-original-preview" aria-label="Originalunderlag">
    <div className="agency-original-header"><div><strong>Originalunderlag</strong><small>{fileName}</small></div><a className="portal-minor-action" href={url} download>Ladda ned</a></div>
    {isImage&&<div className="agency-original-tools" aria-label="Bildverktyg">
      <button type="button" aria-label="Zooma ut" disabled={zoom<=0.5} onClick={()=>setZoom(z=>Math.max(0.5,z-0.25))}>−</button>
      <span aria-live="polite">{Math.round(zoom*100)}%</span>
      <button type="button" aria-label="Zooma in" disabled={zoom>=4} onClick={()=>setZoom(z=>Math.min(4,z+0.25))}>+</button>
      <button type="button" aria-label="Rotera 90 grader" onClick={()=>setRotation(r=>(r+90)%360)}>↻ Rotera</button>
      <button type="button" onClick={()=>{setZoom(1);setRotation(0);}}>Anpassa</button>
    </div>}
    {loading&&<p role="status" className="agency-original-message">Hämtar original …</p>}
    {error&&<div className="agency-original-message"><p role="status">{error}</p><button className="portal-minor-action" type="button" onClick={()=>setAttempt(a=>a+1)}>Försök igen</button></div>}
    {preview?.type==='image'&&<div ref={stage} className="agency-original-stage" tabIndex={0} aria-label="Rullningsbar originalbild">
      <div className="agency-original-canvas" style={w&&h?{width:swapped?h:w,height:swapped?w:h}:undefined}>
        <img src={preview.url} alt={'Original: '+fileName} onLoad={e=>{setDimensions({width:e.currentTarget.naturalWidth,height:e.currentTarget.naturalHeight});onReady?.(true);}} onError={()=>{onReady?.(false);setError('Bilden kunde inte visas. Ladda ned originalet.');setPreview(null);}} style={w&&h?{width:w,height:h,transform:'translate(-50%, -50%) rotate('+rotation+'deg)'}:undefined}/>
      </div>
    </div>}
    {preview?.type==='pdf'&&<AgencyPdfPreview blob={preview.blob} fileName={fileName} onRetry={()=>setAttempt(a=>a+1)}/>}
  </section>;
}
