// The server exposes numeric enums. Unknown values fail closed instead of
// displaying misleading booked/ready counts. Counts describe selected uploaded
// documents, not the accounting period or all bank transactions.
export const DecisionState={Unavailable:0,Excluded:1,Processing:2,WaitingForPayment:3,
  DocumentReview:4,SystemReview:5,OutsidePilot:6,PreviewReady:7,Booked:8,Reversed:9} as const;
type DocumentSelection={id:string;revision?:string;kind:string;month:string;status:string;analysisState:string;incomeStatementJson?:string|null;fileName:string;supplier?:string|null};
export type DecisionSelection={id:string;revision:string;name:string};
type DecisionItem={documentId:string;documentRevision:string|null;state:number;issues:number[];journalEntryId:string|null;registrationNumber:number|null;reversalId:string|null;replacementId:string|null};
type DecisionSetup={kind:number;scopeId:string};
export type DecisionOverview={items:DecisionItem[];sharedSetup:DecisionSetup[]};
const uuid=/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export function selectDecisionDocuments(documents:readonly DocumentSelection[],month:string):DecisionSelection[]{
  const selected=new Map<string,DecisionSelection>();
  for(const d of documents){
    if(d.month!==month||d.status==='excluded'||d.analysisState==='income_review'||d.incomeStatementJson||
      (d.kind!=='receipt'&&d.kind!=='invoice'))continue;
    // Do not display a partial summary if a selected source lacks a revision.
    if(!uuid.test(d.id)||!d.revision||!uuid.test(d.revision)||selected.has(d.id.toLowerCase()))return [];
    selected.set(d.id.toLowerCase(),{id:d.id.toLowerCase(),revision:d.revision.toLowerCase(),name:d.supplier?.trim()||d.fileName});
  }
  return [...selected.values()];
}

export function parseDecisionOverview(raw:unknown,selection:readonly DecisionSelection[]):DecisionOverview{
  if(!raw||typeof raw!=='object')throw new Error('Invalid decision response');
  const data=raw as DecisionOverview;
  if(!Array.isArray(data.items)||!Array.isArray(data.sharedSetup)||data.items.length!==selection.length)
    throw new Error('Incomplete decision response');
  const expected=new Map(selection.map(d=>[d.id,d]));
  const seen=new Set<string>();
  for(const row of data.items){
    if(!row||typeof row.documentId!=='string'||!expected.has(row.documentId)||seen.has(row.documentId)||
      !Number.isInteger(row.state)||row.state<0||row.state>9||
      !Array.isArray(row.issues)||row.issues.some(i=>!Number.isInteger(i)||i<0||i>12))
      throw new Error('Invalid decision item');
    seen.add(row.documentId);
    if(row.state===DecisionState.Unavailable||row.state===DecisionState.Excluded)
      throw new Error('Document selection changed');
    const historical=row.state===DecisionState.Booked||row.state===DecisionState.Reversed;
    if(!historical&&row.documentRevision!==expected.get(row.documentId)?.revision)
      throw new Error('Document revision changed');
    if(historical&&(!row.documentRevision||!uuid.test(row.documentRevision)||
      !row.journalEntryId||!uuid.test(row.journalEntryId)||!Number.isSafeInteger(row.registrationNumber)||
      Number(row.registrationNumber)<=0||(row.state===DecisionState.Reversed&&(!row.reversalId||!uuid.test(row.reversalId)))))
      throw new Error('Missing definitive journal identity');
  }
  for(const setup of data.sharedSetup){
    if(!setup||(setup.kind!==0&&setup.kind!==1)||typeof setup.scopeId!=='string'||!uuid.test(setup.scopeId))
      throw new Error('Invalid shared setup');
  }
  return {items:data.items,sharedSetup:data.sharedSetup};
}

export function summarizeDecisions(overview:DecisionOverview){
  const count=(state:number)=>overview.items.filter(i=>i.state===state).length;
  return {booked:count(DecisionState.Booked),reversed:count(DecisionState.Reversed),
    processing:count(DecisionState.Processing),waiting:count(DecisionState.WaitingForPayment),
    review:count(DecisionState.DocumentReview),system:count(DecisionState.SystemReview)+count(DecisionState.OutsidePilot),
    preview:count(DecisionState.PreviewReady),
    sharedSetup:new Set(overview.sharedSetup.map(s=>s.kind+':'+s.scopeId)).size};
}
