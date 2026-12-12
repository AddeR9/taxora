import { useId } from 'react';
import type { ReactNode } from 'react';

export function DocumentReviewAction({open,disabled,primary,onToggle,label,children}:{open:boolean;disabled:boolean;primary:boolean;onToggle:()=>void;label:string;children:ReactNode}){
  const panelId=useId();
  return <>
    <button type="button" className={'taxora-allocation-action taxora-review-action'+(primary&&!open?' is-primary':'')} aria-expanded={open} aria-controls={panelId} disabled={disabled} onClick={onToggle}>
      {open?'Stäng':label}
      <svg viewBox="0 0 20 20" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d={open?'m5 12 5-5 5 5':'m5 8 5 5 5-5'}/></svg>
    </button>
    <div id={panelId} hidden={!open}>{open?children:null}</div>
  </>;
}
