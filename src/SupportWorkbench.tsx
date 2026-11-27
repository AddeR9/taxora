import { useState } from 'react';
import './support-workbench.css';

const samples = [
  { id: 'DEMO-001', company: 'Exempel Taxi 1', title: 'Tankkvitto', date: '2027-02-09', total: '500', vat: '100', issue: 'Moms saknas', type: 'analysis' },
  { id: 'DEMO-002', company: 'Exempel Taxi 2', title: 'Verkstadsfaktura', date: '2027-02-11', total: '1500', vat: '300', issue: 'Okänd kostnadstyp', type: 'posting' },
  { id: 'DEMO-003', company: 'Exempel Taxi 3', title: 'Biltvätt', date: '2027-02-14', total: '250', vat: '50', issue: 'Datum saknas', type: 'analysis' },
];
type Action = { id: string; kind: string; reason: string; proposal: string };
export function SupportWorkbench() {
  const [filter, setFilter] = useState('all');
  const [selected, setSelected] = useState(samples[0].id);
  const [actions, setActions] = useState<Action[]>([]);
  const [reason, setReason] = useState('');
  const [proposal, setProposal] = useState('');
  const [original, setOriginal] = useState(false);
  const visible = samples.filter(c => filter === 'all' || c.type === filter);
  const current = visible.find(c => c.id === selected) ?? visible[0];
  const index = visible.indexOf(current);
  const change = (id: string) => { setSelected(id); setReason(''); setProposal(''); setOriginal(false); };
  const completed = actions.find(a => a.id === current.id);
  const submit = (kind: string) => {
    if (!reason.trim() || completed || (kind === 'Rättelseförslag' && !proposal.trim())) return;
    setActions(a => [...a, { id: current.id, kind, reason: reason.trim(), proposal: kind === 'Rättelseförslag' ? proposal.trim() : '' }]);
    setReason(''); setProposal('');
  };
  return <section className="support-workbench" aria-label="Supportdemo">
    <div className="support-note"><strong>Supportdemo – fiktiva underlag</strong><p>Inga kundoriginal öppnas. Åtgärder och historik simuleras endast i webbläsaren.</p></div>
    <div className="support-controls"><label>Feltyp <select value={filter} onChange={e => { setFilter(e.target.value); change(''); }}><option value="all">Alla fel</option><option value="analysis">Dokumenttolkning</option><option value="posting">Konteringsförslag</option></select></label><button type="button" onClick={() => {setActions([]);setFilter('all');change(samples[0].id);}}>Återställ demo</button></div>
    <div className="support-layout"><aside className="support-card"><h2>Ärenden ({visible.length})</h2>{visible.map(c => <button className="support-case" key={c.id} type="button" aria-pressed={current.id===c.id} onClick={() => change(c.id)}><strong>{c.title}</strong><small>{c.company}</small><small>{actions.some(a=>a.id===c.id)?'Hanterat i demo':c.issue}</small></button>)}</aside>
      <section className="support-card"><div className="support-controls"><button type="button" disabled={index===0} onClick={()=>change(visible[index-1].id)}>Föregående</button><span>{index+1} av {visible.length}</span><button type="button" disabled={index===visible.length-1} onClick={()=>change(visible[index+1].id)}>Nästa</button></div>
        <h2>{current.title}</h2><p>{current.company} · {current.id}</p><div className="support-compare"><div className="support-card"><h3>Fiktivt original</h3><button type="button" aria-expanded={original} onClick={()=>setOriginal(v=>!v)}>{original?'Dölj original':'Visa original'}</button>{original&&<dl><dt>Datum</dt><dd>{current.date}</dd><dt>Totalt</dt><dd>{current.total} kr</dd><dt>Moms</dt><dd>{current.vat} kr</dd></dl>}</div><div className="support-card"><h3>AI:s tolkning (exempel)</h3><p>{current.issue}</p></div></div>
        {completed?<p role="status">{completed.kind} registrerad i demon. Inget riktigt underlag ändrat.</p>:<div className="support-actions"><label>Rättelseförslag<textarea maxLength={400} value={proposal} onChange={e=>setProposal(e.target.value)}/></label><label>Anledning (obligatorisk)<textarea maxLength={250} value={reason} onChange={e=>setReason(e.target.value)}/></label><div className="support-controls"><button type="button" disabled={!reason.trim()||!proposal.trim()} onClick={()=>submit('Rättelseförslag')}>Spara demoförslag</button><button type="button" disabled={!reason.trim()} onClick={()=>submit('Omanalys')}>Simulera omanalys</button></div></div>}
      </section></div>
    <section className="support-card"><h2>Åtgärdshistorik · Demo</h2>{actions.length===0?<p>Inga åtgärder ännu.</p>:actions.map(a=><article key={a.id}><strong>{a.id} · {a.kind}</strong><p>{a.reason}</p>{a.proposal&&<p>{a.proposal}</p>}</article>)}</section>
  </section>;
}
