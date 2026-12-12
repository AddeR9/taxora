import type {BankCostMonth} from './bankApi';
import {bankReconciliationSources,linkedProgress} from './bankReconciliationView';
import {BankSourceIcon} from '@/shared/ui/BankSourceIcon';
import {bankIdentity,bankIdentities} from '@/shared/ui/bankIdentity';
import {formatDocumentAmount} from '@/features/documents/costSummary';

function Progress({confirmed,linked}:{confirmed:number;linked:number}){
  return <div className="taxora-bank-progress" role="progressbar" aria-label="Kopplade bankbetalningar"
    aria-valuemin={0} aria-valuemax={100} aria-valuenow={Math.round(linkedProgress(confirmed,linked))}>
    <span style={{width:linkedProgress(confirmed,linked)+'%'}}/>
  </div>;
}
export function BankReconciliationSummary({month}:{month:BankCostMonth}){
  const sources=bankReconciliationSources(month);
  const known=sources.filter(s=>bankIdentity(s.bankSource)!=='unknown').length;
  return <section className="taxora-income-section taxora-bank-reconciliation">
    <details>
      <summary>
        <span className="taxora-bank-summary-heading">
          <span className="taxora-bank-logo-stack">{sources.map(s=><BankSourceIcon key={s.bankSource} bank={s.bankSource} size={26}/>)}</span>
          <strong>Bankavstämning</strong><svg className="taxora-bank-summary-chevron" width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" aria-hidden="true"><path d="m6 9 6 6 6-6"/></svg>
        </span>
        <Progress confirmed={month.confirmedCount} linked={month.linkedCount}/>
        <span className="taxora-bank-summary-status">
          <span>{month.confirmedCount?month.linkedCount+' av '+month.confirmedCount+' kopplade':'Inga bekräftade köp'}</span>
          <small>{known?known+(known===1?' bank':' banker')+(known<sources.length?' + okänd källa':''):'Okänd bankkälla'}</small>
        </span>
      </summary>
      <div className="taxora-bank-source-details">
        {sources.map(s=><div className="taxora-bank-source-detail" key={s.bankSource}>
          <BankSourceIcon bank={s.bankSource} size={28}/>
          <div><strong>{bankIdentity(s.bankSource)==='unknown'?'Okänd bankkälla':bankIdentities[bankIdentity(s.bankSource)].name}</strong>
            <Progress confirmed={s.confirmedCount} linked={s.linkedCount}/>
            <small>{s.confirmedCount?s.linkedCount+' av '+s.confirmedCount+' kopplade':'Inga bekräftade köp'}</small>
            <small>{formatDocumentAmount(s.linkedAmount,'SEK')} kopplat · {formatDocumentAmount(s.confirmedAmount-s.linkedAmount,'SEK')} utan koppling</small>
          </div>
        </div>)}
        <small>En betalning utan bankkoppling behöver inte vara felaktig.</small>
      </div>
    </details>
  </section>;
}
