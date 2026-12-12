import { useState } from 'react';
import { demoAccounts, demoSummary, initialVouchers, sampleReceipt } from '@/features/ledger-demo/ledgerDemo';
import type { DemoVoucher } from '@/features/ledger-demo/ledgerDemo';
import '@/features/ledger-demo/ledger-preview.css';

type View = 'overview' | 'journal' | 'accounts' | 'reports';
const labels = {
  sv: { overview: 'Översikt', journal: 'Grundbok', accounts: 'Huvudbok', reports: 'Rapporter' },
  en: { overview: 'Overview', journal: 'Journal', accounts: 'General ledger', reports: 'Reports' },
};
const money = (ore: number, sv: boolean) => new Intl.NumberFormat(sv ? 'sv-SE' : 'en-GB', {
  style: 'currency', currency: 'SEK', minimumFractionDigits: 2, maximumFractionDigits: 2,
}).format(ore / 100);
const number = (id: number) => 'A' + String(id).padStart(3, '0');

export function LedgerPreview({ sv = true }: { sv?: boolean }) {
  const t = (swedish: string, english: string) => sv ? swedish : english;
  const [view, setView] = useState<View>('overview');
  const [posted, setPosted] = useState(false);
  const [confirmed, setConfirmed] = useState(false);
  const [review, setReview] = useState(false);
  const [account, setAccount] = useState('1930');
  const [month, setMonth] = useState('all');
  const [feedback, setFeedback] = useState('');
  const vouchers = posted ? [...initialVouchers, sampleReceipt] : initialVouchers;
  const visible = vouchers.filter(v => month === 'all' || v.date.startsWith(month));
  const summary = demoSummary(visible);
  const format = (ore: number) => money(ore, sv);
  const accountName = (code: string) => demoAccounts.find(a => a.code === code)?.name ?? code;
  const description = (v: DemoVoucher) => sv ? v.title : (
    v.number === 2 ? 'Workshop – example' : v.number === 4 ? 'Fuel receipt – example' : 'Taxi sales – example');
  const metrics = [
    [t('Intäkter exkl. moms', 'Revenue excluding VAT'), summary.income],
    [t('Kostnader exkl. moms', 'Expenses excluding VAT'), summary.expenses],
    [t('Resultat före skatt', 'Profit before tax'), summary.result],
    [t('Moms – exempelperiod', 'VAT – example period'), summary.vat],
  ] as const;
  const reset = () => {
    setPosted(false); setConfirmed(false); setReview(false); setView('overview');
    setMonth('all'); setAccount('1930'); setFeedback('');
  };

  function VoucherTable({ voucher }: { voucher: DemoVoucher }) {
    return <div className="ledger-table-scroll" tabIndex={0} role="region" aria-label={t('Konteringsrader', 'Posting lines')}>
      <table className="ledger-table">
        <thead><tr><th scope="col">{t('Konto','Account')}</th><th scope="col">{t('Debet','Debit')}</th><th scope="col">{t('Kredit','Credit')}</th></tr></thead>
        <tbody>{voucher.lines.map(line => <tr key={line.account}>
          <th scope="row">{line.account} · {accountName(line.account)}</th>
          <td>{line.debit ? format(line.debit) : '–'}</td><td>{line.credit ? format(line.credit) : '–'}</td>
        </tr>)}</tbody>
        <tfoot><tr><th scope="row">{t('Totalt','Total')}</th>
          <td>{format(voucher.lines.reduce((a,l) => a+l.debit,0))}</td>
          <td>{format(voucher.lines.reduce((a,l) => a+l.credit,0))}</td></tr></tfoot>
      </table>
    </div>;
  }

  return <section className="ledger-preview" aria-labelledby="ledger-preview-title">
    <div className="ledger-preview-head">
      <div><span className="eyebrow">{t('TAXORA · FÖRHANDSVISNING','TAXORA · PREVIEW')}</span>
        <h1 id="ledger-preview-title">{t('Din bokföring','Your bookkeeping')}</h1>
        <p>{t('Följ din ekonomi och se vad som behöver din hjälp.','Follow your finances and see what needs your attention.')}</p>
      </div>
      <button type="button" className="ledger-secondary" onClick={reset}>{t('Återställ demo','Reset demo')}</button>
    </div>
    <aside className="ledger-demo-notice" role="note"><strong>{t('Demoläge – endast påhittade uppgifter.','Demo mode – synthetic data only.')}</strong>
      <p>{t('Inga kunduppgifter används, ingen bokföring sparas och ingen deklaration skickas.','No customer data is used, no accounting is saved and no tax return is submitted.')}</p></aside>
    <nav className="ledger-nav" aria-label={t('Bokföringsvyer','Bookkeeping views')}>
      {(Object.keys(labels.sv) as View[]).map(key => <button key={key} type="button"
        aria-current={view === key ? 'page' : undefined} onClick={() => setView(key)}>{labels[sv ? 'sv' : 'en'][key]}</button>)}
    </nav>
    <div className="ledger-toolbar"><strong>{t('Räkenskapsår 2027','Fiscal year 2027')}</strong>
      <label>{t('Period','Period')} <select value={month} onChange={e => setMonth(e.target.value)}>
        <option value="all">{t('Hela året','Full year')}</option><option value="2027-01">{t('Januari','January')}</option>
        <option value="2027-02">{t('Februari','February')}</option>
      </select></label>
    </div>
    {view === 'overview' && <>
      <div className="ledger-metrics">{metrics.map(([label, amount]) => <article className="ledger-card" key={label}>
        <span>{label}</span><strong>{format(amount)}</strong>
      </article>)}</div>
      <section className="ledger-card ledger-actions">
        <div><span className={posted ? 'taxora-chip taxora-chip-success' : 'taxora-chip taxora-chip-warning'}>
          {posted ? t('Demokvittot klart','Demo receipt complete') : t('1 underlag behöver din hjälp','1 document needs attention')}
        </span><h2>{posted ? t('Inget mer att göra i demon','Nothing else to do in the demo') : t('Kontrollera ett tankkvitto','Check a fuel receipt')}</h2>
          <p>{posted ? t('Exempelverifikationen visas nu i grundboken och huvudboken.','The sample voucher is now in the journal and general ledger.')
            : t('Taxora har ett exempel på ett konteringsförslag som du kan kontrollera.','Taxora has a sample posting suggestion for you to review.')}</p></div>
        <button type="button" className="ledger-primary" onClick={() => posted ? setView('journal') : setReview(v => !v)}
          aria-expanded={posted ? undefined : review}>{posted ? t('Visa grundbok','View journal') : review ? t('Dölj kvitto','Hide receipt') : t('Granska kvitto','Review receipt')}</button>
      </section>
      {review && !posted && <section className="ledger-card ledger-receipt" aria-labelledby="ledger-review-title">
        <div className="ledger-receipt-original"><span>{t('FIKTIVT KVITTO','SYNTHETIC RECEIPT')}</span>
          <h3>{t('Exempel bensinstation','Example petrol station')}</h3><time dateTime="2027-02-09">2027-02-09</time>
          <dl><dt>{t('Drivmedel exkl. moms','Fuel excl. VAT')}</dt><dd>{format(40000)}</dd>
            <dt>{t('Moms','VAT')}</dt><dd>{format(10000)}</dd><dt>{t('Betalat med företagskort','Paid by business card')}</dt><dd>{format(50000)}</dd></dl>
        </div>
        <div className="ledger-review-main"><h2 id="ledger-review-title">{t('Kontrollera uppgifterna','Check the details')}</h2>
          <p>{t('I detta exempel är hela momsen avdragsgill och betalningen gjord från företagskontot.','In this example all VAT is deductible and payment is from the business account.')}</p>
          <details><summary>{t('Visa konteringsförslag','Show posting suggestion')}</summary><VoucherTable voucher={sampleReceipt}/></details>
          <label className="ledger-confirm"><input type="checkbox" checked={confirmed} onChange={e => setConfirmed(e.target.checked)}/>
            {t('Jag har kontrollerat uppgifterna i demokvittot.','I have checked the sample receipt.')}</label>
          <button type="button" className="ledger-primary" disabled={!confirmed} onClick={() => {
            if (!confirmed || posted) return;
            setPosted(true); setReview(false); setMonth('all');
            setFeedback(t('Demoverifikation A004 skapad. Ingen riktig bokföring har sparats.','Demo voucher A004 created. No real accounting has been saved.'));
          }}>{t('Simulera bokföring','Simulate posting')}</button>
        </div>
      </section>}
      <section className="ledger-card"><h2>{t('Månadsöversikt','Monthly overview')}</h2>
        {['2027-02','2027-01'].filter(m => month === 'all' || m === month).map(m => {
          const totals = demoSummary(vouchers.filter(v => v.date.startsWith(m)));
          return <div className="ledger-month" key={m}><div><strong>{m.endsWith('02') ? t('Februari 2027','February 2027') : t('Januari 2027','January 2027')}</strong>
            <small>{t('Intäkter exkl. moms','Revenue excl. VAT')}: {format(totals.income)}</small></div>
            <span className={'taxora-chip taxora-chip-' + (m.endsWith('02') && !posted ? 'warning' : 'neutral')}>
              {m.endsWith('02') && !posted ? t('1 att kontrollera','1 to check') : t('Inga öppna demoärenden','No open demo items')}</span>
          </div>;
        })}
      </section>
    </>}
    {view === 'journal' && <section className="ledger-card"><h2>{t('Grundbok','Journal')}</h2>
      <p>{t('Exempelverifikationer i datumordning. Öppna en rad för att se debet och kredit.','Sample vouchers by date. Open a row to view debits and credits.')}</p>
      {visible.map(v => <details key={v.number} className="ledger-voucher"><summary>
        <span><strong>{number(v.number)}</strong> {description(v)}</span><time dateTime={v.date}>{v.date}</time>
      </summary><VoucherTable voucher={v}/></details>)}
      {!visible.length && <p>{t('Inga verifikationer i perioden.','No vouchers in this period.')}</p>}
    </section>}
    {view === 'accounts' && <section className="ledger-card"><h2>{t('Huvudbok','General ledger')}</h2>
      <label className="ledger-account-select">{t('Välj konto','Select account')} <select value={account} onChange={e => setAccount(e.target.value)}>
        {demoAccounts.map(a => <option key={a.code} value={a.code}>{a.code} – {a.name}</option>)}
      </select></label>
      <p>{t('Periodens förändring – ingående balanser ingår inte.','Movement during the period – opening balances are not included.')}</p>
      <div className="ledger-table-scroll" tabIndex={0} role="region" aria-label={t('Kontohändelser','Account movements')}><table className="ledger-table">
        <thead><tr><th scope="col">{t('Verifikation','Voucher')}</th><th scope="col">{t('Debet','Debit')}</th><th scope="col">{t('Kredit','Credit')}</th><th scope="col">{t('Förändring','Movement')}</th></tr></thead>
        <tbody>{visible.flatMap(v => v.lines.filter(l => l.account === account).map(l => <tr key={v.number}>
          <th scope="row">{number(v.number)} · {v.date}</th><td>{format(l.debit)}</td><td>{format(l.credit)}</td><td>{format(l.debit - l.credit)}</td>
        </tr>))}</tbody><tfoot><tr><th scope="row">{t('Totalt','Total')}</th>
          <td>{format(visible.flatMap(v=>v.lines).filter(l=>l.account===account).reduce((a,l)=>a+l.debit,0))}</td>
          <td>{format(visible.flatMap(v=>v.lines).filter(l=>l.account===account).reduce((a,l)=>a+l.credit,0))}</td>
          <td>{format(visible.flatMap(v=>v.lines).filter(l=>l.account===account).reduce((a,l)=>a+l.debit-l.credit,0))}</td>
        </tr></tfoot></table></div>
    </section>}
    {view === 'reports' && <section className="ledger-card"><h2>{t('Rapporter','Reports')}</h2>
      <div className="ledger-metrics">{metrics.map(([label, amount]) => <article className="ledger-card" key={label}>
        <span>{label}</span><strong>{format(amount)}</strong></article>)}</div>
      <p>{t('Beloppen är en sammanställning av exempelverifikationer, inte en färdig momsdeklaration.','Amounts summarize sample vouchers, not a completed VAT return.')}</p>
      {[t('Momsdeklaration','VAT return'),t('Förenklat årsbokslut','Simplified annual accounts'),t('NE-bilaga','NE tax annex'),t('SIE4-export','SIE4 export')].map(label =>
        <div className="ledger-month" key={label}><strong>{label}</strong><span className="taxora-chip taxora-chip-neutral">{t('Kommande','Coming later')}</span></div>)}
    </section>}
    <p className="ledger-live" role="status">{feedback}</p>
  </section>;
}
