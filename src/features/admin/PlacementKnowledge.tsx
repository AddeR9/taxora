import { useEffect, useState } from 'react';

type Item = { id: string; version: number; label: string; phrase: string; category: string; expenseAccount: string; vat: 'deductible' | 'not_deductible'; approvedAt: string; revokedAt: string | null; revokeReason: string | null; proposals: number; accepted: number; rejected: number; open: number; organizations: number; rejectingOrganizations: number; needsReview: boolean };
type Suggestion = { id: string; agency: string; label: string; phrase: string; category: string; expenseAccount: string; vat: 'deductible' | 'not_deductible'; suggestedAt: string };
type Data = { flagThreshold: number; categoryLabels: Record<string, string>; items: Item[]; suggestions?: Suggestion[] };
const path = '/api/admin/placement-knowledge';

export function PlacementKnowledge() {
  const [data, setData] = useState<Data>();
  const [showRevoked, setShowRevoked] = useState(false);
  const [revoking, setRevoking] = useState<Item | null>(null);
  const [reason, setReason] = useState('');
  const [confirmed, setConfirmed] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [notice, setNotice] = useState('');
  const [version, refresh] = useState(0);
  useEffect(() => {
    const controller = new AbortController();
    fetch(path, { signal: controller.signal, cache: 'no-store', credentials: 'include' }).then(async r => {
      if (!r.ok) throw new Error();
      const result = await r.json() as Data;
      if (!controller.signal.aborted) setData(result);
    }).catch(() => { if (!controller.signal.aborted) setError('Kunde inte läsa inlärda placeringar. Kontrollera att funktionen är aktiverad.'); });
    return () => controller.abort();
  }, [version]);
  async function revoke() {
    if (!revoking || !confirmed || busy) return;
    setBusy(true); setError(''); setNotice('');
    try {
      const csrf = await fetch('/api/auth/csrf', { cache: 'no-store', credentials: 'include' });
      if (!csrf.ok) throw new Error('Sessionen behöver förnyas.');
      const { token } = await csrf.json();
      const r = await fetch(path + '/' + encodeURIComponent(revoking.id) + '/revoke', {
        method: 'POST', credentials: 'include', headers: { 'X-Taxora-CSRF': token, 'Content-Type': 'application/json' },
        body: JSON.stringify({ version: revoking.version, confirmed: true, reason: reason.trim() || null })
      });
      const body = await r.json().catch(() => ({}));
      if (!r.ok) throw new Error(body.message ?? 'Kunde inte återkalla.');
      setNotice(body.message); setRevoking(null); setReason(''); setConfirmed(false); refresh(v => v + 1);
    } catch (e) { setError(e instanceof Error ? e.message : 'Kunde inte återkalla.'); }
    finally { setBusy(false); }
  }
  const items = data?.items.filter(i => showRevoked || !i.revokedAt) ?? [];
  async function decide(s: Suggestion, approve: boolean) {
    if (busy) return;
    setBusy(true); setError(''); setNotice('');
    try {
      const csrf = await fetch('/api/auth/csrf', { cache: 'no-store', credentials: 'include' });
      if (!csrf.ok) throw new Error('Sessionen behöver förnyas.');
      const { token } = await csrf.json();
      const r = await fetch('/api/admin/placement-suggestions/' + encodeURIComponent(s.id) + '/decide', {
        method: 'POST', credentials: 'include', headers: { 'X-Taxora-CSRF': token, 'Content-Type': 'application/json' },
        body: JSON.stringify({ approve, confirmed: true })
      });
      const body = await r.json().catch(() => ({}));
      if (!r.ok) throw new Error(body.message ?? 'Kunde inte spara beslutet.');
      setNotice(body.message); refresh(v => v + 1);
    } catch (e) { setError(e instanceof Error ? e.message : 'Kunde inte spara beslutet.'); }
    finally { setBusy(false); }
  }
  const flagged = data?.items.filter(i => i.needsReview).length ?? 0;
  return <section className="support-card taxora-placement-knowledge">
    <h2>Inlärda placeringar</h2>
    {data && <p>{flagged > 0 ? <strong>{flagged} behöver ses över.</strong> : 'Inga varningar.'} En placering flaggas när minst {data.flagThreshold} olika företag har svarat att den inte stämmer. Siffrorna är sammanräknade och visar inga företag eller underlag.</p>}
    {error && <p role="alert" className="taxora-admin-error">{error}</p>}
    {notice && <p role="status" className="support-feedback">{notice}</p>}
    {!!data?.suggestions?.length && <div className="taxora-placement-suggestions"><h3>Förslag från byråer ({data.suggestions.length})</h3>
      <p>En byrå har konterat ett underlag och föreslår att Taxora lär sig det. Godkänn bara om det gäller alla företag.</p>
      <div className="taxora-admin-scroll"><table><thead><tr><th>Sökfras → benämning</th><th>Placering</th><th>Från</th><th>Åtgärd</th></tr></thead>
        <tbody>{data.suggestions.map(s => <tr key={s.id}>
          <td><strong>{s.phrase}</strong> → {s.label}</td>
          <td>{data.categoryLabels[s.category] ?? s.category} · {s.expenseAccount} · {s.vat === 'deductible' ? 'moms dras av' : 'ingen moms dras av'}</td>
          <td>{s.agency}<br/><small>{new Date(s.suggestedAt).toLocaleDateString('sv-SE')}</small></td>
          <td><button type="button" className="support-primary" disabled={busy} onClick={() => void decide(s, true)}>Godkänn</button> <button type="button" disabled={busy} onClick={() => void decide(s, false)}>Avvisa</button></td>
        </tr>)}</tbody></table></div></div>}
    {data && <label className="support-check"><input type="checkbox" checked={showRevoked} onChange={e => setShowRevoked(e.target.checked)}/> Visa återkallade</label>}
    {data && (items.length === 0 ? <p>Inga inlärda placeringar ännu.</p> : <div className="taxora-admin-scroll"><table>
      <thead><tr><th>Sökfras → benämning</th><th>Placering</th><th>Godkända</th><th>Stämmer inte</th><th>Väntar</th><th>Företag</th><th>Status</th><th>Åtgärd</th></tr></thead>
      <tbody>{items.map(i => <tr key={i.id} className={i.needsReview ? 'taxora-kpi-attention' : undefined}>
        <td><strong>{i.phrase}</strong> → {i.label}<br/><small>Inlärd {new Date(i.approvedAt).toLocaleDateString('sv-SE')}</small></td>
        <td>{data.categoryLabels[i.category] ?? i.category} · {i.expenseAccount} · {i.vat === 'deductible' ? 'moms dras av' : 'ingen moms dras av'}</td>
        <td>{i.accepted}</td><td>{i.rejected}{i.rejectingOrganizations > 0 && <small> ({i.rejectingOrganizations} företag)</small>}</td><td>{i.open}</td><td>{i.organizations}</td>
        <td>{i.revokedAt ? <>Återkallad {new Date(i.revokedAt).toLocaleDateString('sv-SE')}{i.revokeReason && <><br/><small>{i.revokeReason}</small></>}</> : i.needsReview ? <strong>Behöver ses över</strong> : 'Aktiv'}</td>
        <td>{!i.revokedAt && <button type="button" disabled={busy} onClick={() => { setRevoking(i); setReason(''); setConfirmed(false); setError(''); }}>Återkalla</button>}</td>
      </tr>)}</tbody></table></div>)}
    {revoking && <form className="support-actions" onSubmit={e => { e.preventDefault(); void revoke(); }}>
      <h3>Återkalla "{revoking.phrase} → {revoking.label}"</h3>
      <p>Inga nya förslag skapas från denna kunskap. {revoking.open > 0 ? revoking.open + ' väntande förslag flyttas till adminkön.' : 'Inga förslag väntar just nu.'} Redan godkända placeringar ändras inte.</p>
      <fieldset disabled={busy}>
        <label>Anledning (valfri)<textarea maxLength={500} value={reason} onChange={e => setReason(e.target.value)}/></label>
        <label className="support-check"><input type="checkbox" checked={confirmed} onChange={e => setConfirmed(e.target.checked)}/> Jag vill återkalla kunskapen</label>
      </fieldset>
      <div className="support-controls"><button type="submit" className="support-primary" disabled={busy || !confirmed}>{busy ? 'Återkallar…' : 'Återkalla'}</button><button type="button" disabled={busy} onClick={() => setRevoking(null)}>Avbryt</button></div>
    </form>}
  </section>;
}
