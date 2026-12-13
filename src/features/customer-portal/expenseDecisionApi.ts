import {parseDecisionOverview} from './expenseDecisionView';
import type {DecisionOverview,DecisionSelection} from './expenseDecisionView';

// Optional server-gated read. Never POST or enable any write feature.
export async function readExpenseDecisions(selection:readonly DecisionSelection[],signal:AbortSignal):Promise<DecisionOverview|null>{
  if(!selection.length)return null;
  const items:DecisionOverview['items']=[],sharedSetup:DecisionOverview['sharedSetup']=[];
  // Keep each GET well below the server's request-line size limit.
  // One bounded request at a time; no partial month count when a batch fails.
  // Chunks are separate snapshots, not a definitive accounting-period report.
  for(let offset=0;offset<selection.length;offset+=100){
    const chunk=selection.slice(offset,offset+100);
    const query=new URLSearchParams();
    for(const doc of chunk)query.append('documentIds',doc.id);
    const response=await fetch('/api/accounting/expense-decisions?'+query,{credentials:'include',cache:'no-store',signal});
    if(response.status===404)return null;
    if(!response.ok||!response.headers.get('content-type')?.includes('application/json'))
      throw new Error('Bokföringsstatus kunde inte hämtas.');
    const page=parseDecisionOverview(await response.json(),chunk);
    items.push(...page.items);sharedSetup.push(...page.sharedSetup);
  }
  return {items,sharedSetup};
}
