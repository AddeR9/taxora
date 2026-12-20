import {ExpenseAliases} from './ExpenseAliases';
import {SharedExpensePatterns} from './SharedExpensePatterns';
import {useEffect,useState} from 'react';
import {LocalExpenseType,type Discovery} from '@/features/documents/LocalExpenseType';

type Item={id:string;revision:string;fileName:string;proposal:Discovery;model:string;version:string;
  candidates:{source:string;scope:string;name:string;score:number}[]};
type Page={currentSpace:string|null;spaces:{space:string|null;count:number}[];organizations:{id:string;name:string}[];sharing:boolean;compared:number;retained:number;groups:{organization:string;count:number;items:Item[]}[];matched:number;reviewed:number;total:number;hasNext:boolean};
export function ExpenseDiscoveryQueue(){
  const [page,setPage]=useState(1);
  const [version,refresh]=useState(0);
  const [data,setData]=useState<Page>();
  const [disabled,setDisabled]=useState(false);
  const [failed,setFailed]=useState(false);
  useEffect(()=>{
    const controller=new AbortController();
    setData(undefined);setFailed(false);
    fetch('/api/admin/expense-discovery?page='+page,{signal:controller.signal,cache:'no-store'})
      .then(r=>{if(r.status===404){if(!controller.signal.aborted)setDisabled(true);return;}if(!r.ok)throw Error();return r.json() as Promise<Page>;})
      .then(d=>{if(!controller.signal.aborted)setData(d);})
      .catch(()=>{if(!controller.signal.aborted)setFailed(true);});
    return ()=>controller.abort();
  },[page,version]);
  async function save(item:Item,name:string|null){
    const csrf=await fetch('/api/auth/csrf',{cache:'no-store'});
    if(!csrf.ok)throw Error();
    const {token}=await csrf.json();
    const res=await fetch('/api/admin/expense-discovery/'+item.id,{method:'PUT',
      headers:{'X-Taxora-CSRF':token,'Content-Type':'application/json'},
      body:JSON.stringify({revision:item.revision,name,dismiss:name===null})});
    if(!res.ok)throw Error();
    refresh(v=>v+1);
  }
  if(disabled)return <p>Upptäckt av nya kostnadstyper är avstängd.</p>;
  if(failed)return <p role="alert">Kunde inte hämta kostnadstyper.</p>;
  if(!data)return <p role="status">Hämtar kostnadstyper…</p>;
  const otherSpaces=data.spaces.filter(s=>s.space!==null&&s.space!==data.currentSpace);
  const inactiveCount=otherSpaces.reduce((sum,s)=>sum+s.count,0);
  return <section>
    {inactiveCount>0&&<p role="status">Varning: {inactiveCount} aktiva exempel finns i en annan vektorrymd
      ({otherSpaces.map(s=>s.space).join(', ')}). {data.currentSpace? 'Aktuell: '+data.currentSpace+'.':'Ingen aktiv vektorrymd.'} De kan bara matchas exakt.</p>}
    {data.sharing&&<SharedExpensePatterns/>}
    <ExpenseAliases organizations={data.organizations}/>
    <p>På sidan · {data.total} underlag · {data.matched} matchningsförslag · {data.reviewed} hanterade</p>
    {data.compared>0&&<p>Av {data.compared} granskade matchningar behölls {data.retained} föreslagna namn.</p>}
    {!data.groups.length&&<p>Inga öppna förslag på den här sidan.</p>}
    {[...data.groups].sort((a,b)=>b.count-a.count).map(g=><article className="support-card" key={g.items[0]!.id}>
      <h3>{g.organization} · {g.count} underlag</h3>
      {g.items.map(item=><div key={item.id}>
        <a href={'/api/admin/documents/'+item.id+'/original'} download>{item.fileName}</a>
        <LocalExpenseType admin busy={false} value={item.proposal} save={name=>save(item,name)}/>
        <details><summary>Analys och jämförelser</summary>
          <p>{item.model} · {item.version} · {item.proposal.parent}</p>
          {item.candidates.map(c=><p key={c.source}>{c.name} · likhet {c.score.toFixed(2)} · {c.scope==="shared"?"Gemensamt mönster":"Lokalt underlag"} {c.source}</p>)}
        </details>
      </div>)}
    </article>)}
    <button disabled={page===1} onClick={()=>setPage(page-1)}>Föregående</button>
    <button disabled={!data.hasNext} onClick={()=>setPage(page+1)}>Nästa</button>
  </section>;
}
