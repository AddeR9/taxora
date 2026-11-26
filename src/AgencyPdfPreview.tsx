import { useEffect, useRef, useState } from 'react';
import type { PDFDocumentProxy, PDFDocumentLoadingTask, RenderTask } from 'pdfjs-dist';
import workerUrl from 'pdfjs-dist/legacy/build/pdf.worker.min.mjs?url';

export function AgencyPdfPreview({blob,fileName,onRetry}:{blob:Blob;fileName:string;onRetry:()=>void}){
  const [document,setDocument]=useState<PDFDocumentProxy|null>(null);
  const [page,setPage]=useState(1);
  const [zoom,setZoom]=useState(1);
  const [rotation,setRotation]=useState(0);
  const [width,setWidth]=useState(320);
  const [loading,setLoading]=useState(true);
  const [rendering,setRendering]=useState(true);
  const [error,setError]=useState('');
  const [renderError,setRenderError]=useState('');
  const stage=useRef<HTMLDivElement>(null);
  const canvas=useRef<HTMLCanvasElement>(null);
  const generation=useRef(0);
  // Serialize renders on the same canvas, including rapid zoom/rotation changes.
  const renderChain=useRef<Promise<void>>(Promise.resolve());
  useEffect(()=>{
    let active=true;
    let task:PDFDocumentLoadingTask|undefined;
    setDocument(null);setLoading(true);setError('');setPage(1);setZoom(1);setRotation(0);
    void (async()=>{
      try{
        const pdfjs=await import('pdfjs-dist/legacy/build/pdf.mjs');
        const bytes=new Uint8Array(await blob.arrayBuffer());
        if(!active)return;
        pdfjs.GlobalWorkerOptions.workerSrc=workerUrl;
        const assets=new URL('/pdfjs-assets/',window.location.origin).href;
        task=pdfjs.getDocument({data:bytes,enableXfa:false,useSystemFonts:true,stopAtErrors:false,
          cMapUrl:assets+'cmaps/',standardFontDataUrl:assets+'standard_fonts/',wasmUrl:assets+'wasm/',iccUrl:assets+'iccs/'});
        const pdf=await task.promise;
        if(active)setDocument(pdf);
      }catch(e){if(active)setError(e instanceof Error&&e.name==='PasswordException'?'PDF-filen är lösenordsskyddad.':'PDF-filen kunde inte läsas i Taxora.');}
      finally{if(active)setLoading(false);}
    })();
    return()=>{active=false;void task?.destroy().catch(()=>{});};
  },[blob]);
  useEffect(()=>{
    const node=stage.current;if(!node)return;
    const resize=()=>setWidth(Math.max(100,node.clientWidth-24));
    resize();const observer=new ResizeObserver(resize);observer.observe(node);
    return()=>observer.disconnect();
  },[]);
  useEffect(()=>{
    if(!document)return;
    const id=++generation.current;let active=true;let task:RenderTask|undefined;
    setRendering(true);setRenderError('');
    renderChain.current=renderChain.current.catch(()=>{}).then(async()=>{
      if(!active||id!==generation.current)return;
      try{
        const pdfPage=await document.getPage(page);
        const target=canvas.current;
        if(!active||id!==generation.current||!target)return;
        const angle=(pdfPage.rotate+rotation)%360;
        const natural=pdfPage.getViewport({scale:1,rotation:angle});
        const view=pdfPage.getViewport({scale:width/natural.width*zoom,rotation:angle});
        // Bound bitmap memory even for oversized or unusually shaped documents.
        const factor=Math.min(window.devicePixelRatio||1,2,Math.sqrt(12_000_000/(view.width*view.height)),8192/view.width,8192/view.height);
        target.width=Math.max(1,Math.floor(view.width*factor));
        target.height=Math.max(1,Math.floor(view.height*factor));
        target.style.width=Math.max(1,Math.floor(view.width))+'px';
        target.style.height=Math.max(1,Math.floor(view.height))+'px';
        task=pdfPage.render({canvas:target,viewport:view,transform:[target.width/view.width,0,0,target.height/view.height,0,0]});
        await task.promise;
      }catch{if(active&&id===generation.current)setRenderError('Sidan kunde inte visas. Försök igen eller ladda ned originalet.');}
      finally{if(active&&id===generation.current)setRendering(false);}
    });
    return()=>{active=false;task?.cancel();};
  },[document,page,zoom,rotation,width]);
  return <>
    <div className="agency-original-tools" aria-label="PDF-verktyg">
      <button type="button" aria-label="Föregående PDF-sida" disabled={!document||page<=1} onClick={()=>setPage(p=>p-1)}>‹</button>
      <span aria-live="polite">{page} / {document?.numPages??'–'}</span>
      <button type="button" aria-label="Nästa PDF-sida" disabled={!document||page>=document.numPages} onClick={()=>setPage(p=>p+1)}>›</button>
      <button type="button" aria-label="Zooma ut" disabled={!document||zoom<=0.5} onClick={()=>setZoom(z=>Math.max(0.5,z-0.25))}>−</button>
      <span>{Math.round(zoom*100)}%</span>
      <button type="button" aria-label="Zooma in" disabled={!document||zoom>=4} onClick={()=>setZoom(z=>Math.min(4,z+0.25))}>+</button>
      <button type="button" aria-label="Rotera 90 grader" disabled={!document} onClick={()=>setRotation(r=>(r+90)%360)}>↻ Rotera</button>
      <button type="button" disabled={!document} onClick={()=>{setZoom(1);setRotation(0);}}>Anpassa</button>
    </div>
    <div ref={stage} className="agency-original-stage agency-pdf-stage" tabIndex={0} aria-label="Rullningsbar PDF-förhandsvisning">
      {(loading||(!error&&rendering))&&<p role="status" className="agency-original-message">Visar PDF …</p>}
      {(error||renderError)&&<div className="agency-original-message"><p role="alert">{error||renderError}</p><button className="portal-minor-action" type="button" onClick={onRetry}>Försök igen</button></div>}
      <canvas ref={canvas} hidden={!document||rendering||!!renderError} role="img" aria-label={fileName+' – sida '+page}/>
    </div>
  </>;
}
