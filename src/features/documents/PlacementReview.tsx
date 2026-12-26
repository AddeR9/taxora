import { useState } from 'react';
import type { DraftDocument } from '@/features/documents/documents-core';
import { acceptAllPlacements, acceptPlacement, rejectPlacement } from '@/features/documents/accountingDocumentsApi';
import type { PlacementPayment } from '@/features/documents/accountingDocumentsApi';
import { formatDocumentAmount, formatDocumentDate } from '@/features/documents/costSummary';
import { CostCategoryIcon } from '@/shared/ui/TaxoraIcon';

const paidWith: Record<string, string> = { card: 'kort', cash: 'kontanter', bank_transfer: 'banköverföring' };
const answers = (evidence?: string | null): [PlacementPayment, string][] => evidence === 'cash'
  ? [['business', 'Från företagets kassa'], ['private', 'Med egna pengar']]
  : [['business', 'Med företagets kort eller konto'], ['private', 'Med eget privat kort eller konto']];

export function PlacementReview({ documents, busy, onChanged }: {
  readonly documents: DraftDocument[]; readonly busy: boolean; readonly onChanged: () => void;
}) {
  const [working, setWorking] = useState(false);
  const [message, setMessage] = useState('');
  const [error, setError] = useState('');
  const [answer, setAnswer] = useState<Record<string, PlacementPayment>>({});
  const waiting = documents.filter(doc => doc.placement && doc.revision);
  const decidable = waiting.filter(doc => doc.placement?.canDecide);
  const ready = decidable.filter(doc => doc.placement?.state === 'proposed');
  const disabled = busy || working;
  const run = async (action: () => Promise<string>) => {
    setWorking(true); setError(''); setMessage('');
    try { setMessage(await action()); onChanged(); }
    catch (e) { setError(e instanceof Error ? e.message : 'Det gick inte just nu. Försök igen.'); }
    finally { setWorking(false); }
  };
  if (waiting.length === 0) return message ? <p role="status" className="taxora-doc-notice">{message}</p> : null;
  return <section className="taxora-placement-review" aria-labelledby="taxora-placement-title">
    <h3 id="taxora-placement-title">Taxora har placerat {waiting.length} underlag åt dig</h3>
    <p>{decidable.length ? 'Titta igenom och godkänn. Stämmer något inte tittar vi på det åt dig.' : 'Din redovisningsbyrå godkänner placeringen.'}</p>
    {error && <p role="alert" className="taxora-doc-message taxora-doc-message-error">{error}</p>}
    {message && <p role="status" className="taxora-doc-notice">{message}</p>}
    {waiting.map(doc => {
      const p = doc.placement!;
      const chosen = answer[doc.id];
      const needsAnswer = p.state === 'needs_payment_answer';
      const unpaid = doc.kind === 'invoice' && !(p.paymentEvidence && paidWith[p.paymentEvidence]);
      return <article key={doc.id} className="taxora-placement-row">
        <div className="taxora-cost-row">
          <CostCategoryIcon category={p.category}/>
          <span className="taxora-report-name"><strong>{doc.supplier || doc.fileName}</strong>
            <small>{[formatDocumentDate(doc.documentDate), p.paymentEvidence && paidWith[p.paymentEvidence] ? 'Betalt med ' + paidWith[p.paymentEvidence] : ''].filter(Boolean).join(' · ')}</small></span>
          {doc.grossAmount != null && <strong className="taxora-report-amount">{formatDocumentAmount(doc.grossAmount, doc.currency)}</strong>}
        </div>
        <p className="taxora-placement-what"><span className="taxora-placement-badge">{p.checkedByTaxora ? 'Kontrollerat av Taxora' : 'Placerad automatiskt'}</span>
          {' '}Placeras som <strong>{p.label}</strong>. {p.deductibleVat > 0 ? 'Du får dra av momsen, ' + formatDocumentAmount(p.deductibleVat, 'SEK') + '.' : 'Ingen moms att dra av.'}{unpaid ? ' När fakturan är betald trycker du "Den är betald", så bokförs den.' : ''}</p>
        {p.canDecide && needsAnswer && <fieldset className="taxora-placement-question" disabled={disabled}>
          <legend>Hur betalades det?</legend>
          {answers(p.paymentEvidence).map(([value, label]) => <label key={value}><input type="radio" name={'placement-' + doc.id} checked={chosen === value} onChange={() => setAnswer(a => ({ ...a, [doc.id]: value }))}/> {label}</label>)}
          <small>Vi frågar bara en gång för varje betalsätt.</small>
        </fieldset>}
        {p.canDecide ? <div className="taxora-placement-actions">
          <button type="button" className="taxora-doc-primary taxora-doc-confirm" disabled={disabled || (needsAnswer && !chosen)}
            onClick={() => void run(() => acceptPlacement(doc.id, p.id, doc.revision!, needsAnswer ? chosen : undefined))}>Godkänn</button>
          <button type="button" className="taxora-doc-link" disabled={disabled}
            onClick={() => void run(() => rejectPlacement(doc.id, p.id, doc.revision!))}>Stämmer inte</button>
        </div> : <small>Väntar på din redovisningsbyrå.</small>}
      </article>;
    })}
    {ready.length > 1 && <button type="button" className="taxora-doc-primary taxora-doc-confirm" disabled={disabled}
      onClick={() => void run(acceptAllPlacements)}>Godkänn alla {ready.length} som är klara</button>}
  </section>;
}
