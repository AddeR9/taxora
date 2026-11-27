import { useState } from 'react';
import { categories, samples, labels, normalize, nextPending, cents } from './supportDemo';
import type { Fields, Audit } from './supportDemo';
import './support-workbench.css';

const money = (s: string) => new Intl.NumberFormat('sv-SE', { style: 'currency', currency: 'SEK' }).format((cents(s) ?? 0) / 100);
const fieldKeys: (keyof Fields)[] = ['date', 'total', 'vat', 'category'];
export function SupportWorkbench() {
  const [filter, setFilter] = useState('all');
  const [selected, setSelected] = useState(samples[0].id);
  const [drafts, setDrafts] = useState<Record<string, Fields>>({});
  const [actions, setActions] = useState<Audit[]>([]);
  const [zoom, setZoom] = useState(100);
  const [rotation, setRotation] = useState(0);
  const [message, setMessage] = useState('');
  const visible = samples.filter(c => filter === 'all' || c.type === filter);
  const current = visible.find(c => c.id === selected);
  const index = current ? visible.indexOf(current) : -1;
  const completed = actions.find(a => a.id === current?.id);
  const fields = current ? completed?.after ?? drafts[current.id] ?? current.interpreted : null;
  const valid = fields ? normalize(fields) : null;
  const change = (id: string) => { setSelected(id); setZoom(100); setRotation(0); setMessage(''); };
  const edit = (key: keyof Fields, value: string) => {
    if (!current || !fields || completed) return;
    setDrafts(old => ({ ...old, [current.id]: { ...fields, [key]: value } }));
  };
  const finish = (action: Audit['action']) => {
    if (!current || completed || (action === 'Godkänt' && !valid)) return;
    const updated: Audit[] = [...actions, { id: current.id, action, actor: 'Support (demo)', timestamp: new Date().toISOString(), before: { ...current.interpreted }, after: action === 'Godkänt' ? valid : null }];
    setActions(updated);
    const next = nextPending(visible, current.id, updated);
    change(next?.id ?? '');
    setMessage(action === 'Godkänt' ? 'Underlaget godkänt i demon.' : 'Markerat för komplettering i demon. Ingen kontakt har skickats.');
  };
  const changeFilter = (value: string) => {
    setFilter(value);
    const next = samples.find(c => (value === 'all' || c.type === value) && !actions.some(a => a.id === c.id));
    change(next?.id ?? '');
  };
  return <section className="support-workbench" aria-label="Supportdemo">
    <div className="support-note"><strong>Supportdemo – fiktiva underlag</strong><p>Inga kundoriginal öppnas och ingen verklig bokföring ändras. Historiken finns bara i webbläsarens minne.</p></div>
    <div className="support-controls"><label>Feltyp <select value={filter} onChange={e => changeFilter(e.target.value)}><option value="all">Alla fel</option><option value="analysis">Dokumenttolkning</option><option value="posting">Konteringsförslag</option></select></label><span>{visible.filter(c => !actions.some(a => a.id === c.id)).length} kvar att hantera</span><button type="button" onClick={() => {setActions([]);setDrafts({});setFilter('all');change(samples[0].id);}}>Återställ demo</button></div>
    {message && <p className="support-feedback" role="status">{message}</p>}
    <div className="support-layout">
      <aside className="support-card"><h2>Ärenden ({visible.length})</h2>{visible.map(c => <button className="support-case" key={c.id} type="button" aria-pressed={current?.id===c.id} onClick={() => change(c.id)}><strong>{c.title}</strong><small>{c.company}</small><small>{actions.find(a => a.id===c.id)?.action ?? c.issue}</small></button>)}</aside>
      {current && fields ? <section className="support-card"><div className="support-controls support-navigation"><button type="button" disabled={index<=0} onClick={()=>change(visible[index-1].id)}>Föregående</button><span>{index+1} av {visible.length}</span><button type="button" disabled={index>=visible.length-1} onClick={()=>change(visible[index+1].id)}>Nästa</button></div>
        <h2>{current.title}</h2><p>{current.company} · {current.id}</p>
        <div className="support-compare">
          <div className="support-card support-preview"><h3>Original · Fiktivt kvitto</h3><div className="support-controls"><button type="button" aria-label="Zooma ut" disabled={zoom<=75} onClick={()=>setZoom(z=>z-25)}>−</button><span>{zoom} %</span><button type="button" aria-label="Zooma in" disabled={zoom>=200} onClick={()=>setZoom(z=>z+25)}>+</button><button type="button" onClick={()=>setRotation(r=>(r+90)%360)}>Rotera</button><button type="button" onClick={()=>{setZoom(100);setRotation(0);}}>Återställ</button></div>
          <div className="support-preview-scroll" tabIndex={0} aria-label="Förhandsvisning, rulla för att se hela kvittot"><div className="support-preview-space" style={{width: (rotation%180===0?240:290)*zoom/100, height:(rotation%180===0?290:240)*zoom/100}}><div className="support-receipt" style={{transform: 'translate(-50%, -50%) rotate('+rotation+'deg) scale('+zoom/100+')'}}><strong>{current.title.toUpperCase()}</strong><small>EXEMPEL · EJ GILTIGT KVITTO</small><time>{current.original.date}</time><hr/><p>{current.original.category}</p><dl><dt>Totalt</dt><dd>{money(current.original.total)}</dd><dt>Varav moms</dt><dd>{money(current.original.vat)}</dd></dl><hr/><small>Fiktivt original</small></div></div></div></div>
          <div className="support-card"><h3>Tolkade uppgifter</h3>{!completed && <p className="support-warning">{current.issue}</p>}
          <div className="support-actions"><label>Datum<input type="date" disabled={!!completed} value={fields.date} aria-invalid={!fields.date} onChange={e=>edit('date',e.target.value)}/></label>
          <label>Belopp (kr)<input inputMode="decimal" disabled={!!completed} value={fields.total} aria-invalid={cents(fields.total)===null || (cents(fields.total)??0)<=0} onChange={e=>edit('total',e.target.value)}/></label>
          <label>Moms (kr)<input inputMode="decimal" disabled={!!completed} value={fields.vat} placeholder="Saknas" aria-invalid={cents(fields.vat)===null || (cents(fields.vat)??0)>(cents(fields.total)??0)} onChange={e=>edit('vat',e.target.value)}/></label>
          <label>Kostnadstyp<select disabled={!!completed} value={fields.category} aria-invalid={!fields.category} onChange={e=>edit('category',e.target.value)}><option value="">Välj kostnadstyp</option>{categories.map(c=><option key={c}>{c}</option>)}</select></label>
          {completed ? <p role="status">{completed.action} · Demo</p> : <><button type="button" className="support-primary" disabled={!valid} onClick={()=>finish('Godkänt')}>Spara och godkänn</button><button type="button" onClick={()=>finish('Behöver kompletteras')}>Kan inte avgöras från originalet</button><small>Kontrollera värdena mot originalet innan du godkänner. Ändringar loggas automatiskt i demon.</small></>}
          </div></div>
        </div></section> : <section className="support-card"><h2>Inga fler öppna ärenden</h2><p>Välj ett tidigare ärende i listan för att se uppgifterna igen.</p></section>}
    </div>
    <section className="support-card"><h2>Åtgärdshistorik · Demo</h2>{actions.length===0?<p>Inga åtgärder ännu.</p>:actions.map(a=><article key={a.id}><strong>{a.id} · {a.action}</strong><p>{a.actor} · {new Date(a.timestamp).toLocaleString('sv-SE')}</p>{a.after && <dl>{fieldKeys.filter(k=>a.before[k]!==a.after?.[k] && (k==='total'||k==='vat'?cents(a.before[k])!==cents(a.after?.[k]??''):true)).map(k=><div key={k}><dt>{labels[k]}</dt><dd>{a.before[k]||'Saknas'} → {a.after?.[k]}</dd></div>)}</dl>}</article>)}</section>
  </section>;
}
