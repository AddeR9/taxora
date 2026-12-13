import { test } from 'node:test';
import assert from 'node:assert/strict';
import {isCostDocument,isPrivateDocument,confirmedAllocation,isFinancingDocument,confirmedFinancingCost,isLeaseDocument,confirmedLeaseCost,formatDocumentDate,formatDocumentAmount} from '../src/features/documents/costSummary.ts';
test('Swedish date and currency presentation', () => {
  assert.equal(formatDocumentDate('2024-05-02'),'2 maj');
  assert.match(formatDocumentAmount(1024.02,'SEK'),/1\s024,02 kr/);
  assert.equal(formatDocumentAmount(2,'EUR'),'2,00 EUR');
});

import {bankCostView,outgoingTotal,searchBankRows} from '../src/features/bank/bankCostView.ts';
const bankRow=(id,amount,queue,category=null,decision='unreviewed')=>({id,amount,description:id,bookingDate:'2025-01-03',suggestion:{queue,category},review:{decision}});
test('cost view groups likely taxi costs, hides private candidates, preserves every row',()=>{
  const rows=[bankRow('wash',-199,'likely_business','car_wash'),bankRow('wash2',-100,'likely_business','car_wash'),bankRow('MAX Hamburgare',-129,'likely_private'),bankRow('unknown',-500,'review'),bankRow('refund',129,'likely_private'),bankRow('confirmed',-5,'likely_private',null,'business')];
  const view=bankCostView(rows);
  assert.deepEqual(view.groups.map(g=>[g.key,g.rows.length]),[['car_wash',2]]);
  assert.equal(outgoingTotal(view.groups[0].rows),299);
  assert.deepEqual(view.filtered.map(r=>r.id),['MAX Hamburgare']);
  assert.deepEqual(view.other.map(r=>r.id),['unknown']);
  assert.deepEqual(view.credits.map(r=>r.id),['refund']);
  assert.deepEqual(view.reviewed.map(r=>r.id),['confirmed']);
  assert.equal(view.groups.flatMap(g=>g.rows).length+view.filtered.length+view.other.length+view.credits.length+view.reviewed.length,rows.length);
  assert.ok(rows.every(r=>r.id==='confirmed'||r.review.decision==='unreviewed'));
  assert.equal(searchBankRows(view.filtered,'max').length,1);
});

import {visibleCostGroups,proposedReviews,reviewKey} from '../src/features/bank/bankCostView.ts';
test('monthly view hides private and unknown, groups stations, preserves confirmed partial amount and excludes financing from bulk',()=>{
  const proposed={...bankRow('station',-125,'likely_business','fuel_or_vehicle_purchase'),review:{version:0,decision:'unreviewed',category:null,businessAmount:null}};
  const confirmed={...bankRow('wash',-100,'likely_business','car_wash','mixed'),review:{version:1,decision:'mixed',category:'car_wash',businessAmount:60}};
  const privateRow={...bankRow('removed',-80,'likely_business','fuel_or_vehicle_purchase','private'),review:{version:1,decision:'private',category:null,businessAmount:0}};
  const rows=[proposed,confirmed,privateRow,bankRow('ICA',-100,'likely_private'),bankRow('loan',-5000,'likely_business','financing')];
  assert.deepEqual(visibleCostGroups(rows).map(g=>[g.key,g.total]),[['car_wash',60],['fuel',125]]);
  assert.deepEqual(proposedReviews(rows).map(r=>[r.transactionId,r.category,r.businessAmount]),[['station','fuel',125]]);
  assert.equal(visibleCostGroups(rows,{[reviewKey(proposed)]:'car_wash'})[0].total,185);
});

test('only current server assessment determines document presentation',()=>{
  const costAssessment={revision:'r1',isCost:true,isPrivate:false,isFinancing:false,isLease:false,allocation:{businessAmount:410,privateAmount:841},financingCost:null,leaseCost:null,amount:410};
  const d={revision:'r1',costAssessment,isExpenseCandidate:false,grossAmount:1251};
  assert.equal(isCostDocument(d),true);
  assert.deepEqual(confirmedAllocation(d),{businessAmount:410,privateAmount:841});
  const privateDoc={...d,costAssessment:{...costAssessment,isCost:false,isPrivate:true,allocation:{businessAmount:0,privateAmount:1251},amount:null}};
  assert.equal(isPrivateDocument(privateDoc),true);
  assert.equal(isCostDocument(privateDoc),false);
  const financing={...d,costAssessment:{...costAssessment,isFinancing:true,financingCost:513.53,allocation:null}};
  assert.equal(isFinancingDocument(financing),true);
  assert.equal(confirmedFinancingCost(financing),513.53);
  const lease={...d,costAssessment:{...costAssessment,isLease:true,leaseCost:5050,allocation:null}};
  assert.equal(isLeaseDocument(lease),true);
  assert.equal(confirmedLeaseCost(lease),5050);
  for(const unavailable of [{...d,revision:'r2'},{...d,costAssessment:null},{...d,costAssessment:undefined},{...d,revision:undefined}]){
    assert.equal(isCostDocument(unavailable),false);
    assert.equal(isPrivateDocument(unavailable),false);
    assert.equal(confirmedAllocation(unavailable),null);
    assert.equal(confirmedFinancingCost(unavailable),null);
    assert.equal(confirmedLeaseCost(unavailable),null);
  }
  assert.equal(isCostDocument({revision:'r1',isExpenseCandidate:true,kind:'invoice',grossAmount:1711}),false);
});

import {currentMonthlyCost} from '../src/features/documents/costSummary.ts';
test('monthly view accepts only a complete current server snapshot',()=>{
  const doc={id:'a',revision:'r1',analysisState:'sorted',status:'needs_review'};
  const summary={total:410,included:1,omitted:0,unclassified:0,incomplete:false};
  const snapshot={month:'2024-05',summary,documents:[doc]};
  assert.equal(currentMonthlyCost(snapshot,[doc]),summary);
  assert.equal(currentMonthlyCost(snapshot,[{...doc,revision:'r2'}]),null);
  assert.equal(currentMonthlyCost(snapshot,[{...doc,analysisState:'processing'}]),null);
  assert.equal(currentMonthlyCost(snapshot,[]),null);
  assert.equal(currentMonthlyCost(snapshot,[doc,{...doc,id:'b'}]),null);
  assert.equal(currentMonthlyCost(undefined,[doc]),null);
  assert.equal(currentMonthlyCost({...snapshot,documents:[doc,doc]},[doc,doc]),null);
});

import {currentPortalAssessment,portalAssessmentLabels} from '../src/features/documents/documentAssessmentView.ts';
test('all portals translate the same assessment without treating classification as review',()=>{
  const value={revision:'r1',costAssessment:{revision:'r1'},reviewState:'needs_review',assessment:{costCategory:'vehicle_insurance',classificationState:'identified'}};
  assert.deepEqual(portalAssessmentLabels(value),{category:'Bilförsäkring',classification:'Identifierad kostnadstyp',review:'Ej granskat'});
  assert.equal(currentPortalAssessment(value,'r1'),value);
  assert.equal(currentPortalAssessment(value,'r2'),null);
  assert.equal(currentPortalAssessment({...value,costAssessment:{revision:'r2'}},'r1'),null);
  assert.equal(portalAssessmentLabels({...value,reviewState:'posted'}).review,'Kontering godkänd');
});

import {bankLinkInput,bankMatchQueue} from '../src/features/bank/bankCostView.ts';
test('match queue exposes ready and pending matches but keeps invoice review individual',()=>{
  const base={...bankRow('payment',-1711,'likely_business','insurance'),review:{version:2,decision:'business',category:'insurance',businessAmount:1711},
    documentMatch:{state:'suggested',documentId:'doc',documentRevision:'rev',matchBasis:'due_date'}};
  const receipt={...base,id:'receipt-payment',documentMatch:{...base.documentMatch,documentId:'receipt',matchBasis:null}};
  const placement={...base,id:'placement',documentMatch:{...base.documentMatch,documentId:'placed',matchBasis:'placement_month'}};
  const pending={...base,id:'pending',review:{version:0,decision:'unreviewed',category:null,businessAmount:null}};
  const linked={...base,id:'linked',documentMatch:{...base.documentMatch,state:'linked'}};
  const ambiguous={...base,id:'ambiguous',documentMatch:{state:'ambiguous'}};
  const stale={...base,id:'stale',documentMatch:{...base.documentMatch,state:'stale'}};
  const privateRow={...base,id:'private',review:{version:3,decision:'private',category:null,businessAmount:0}};
  const missingRevision={...base,id:'missing',documentMatch:{state:'suggested',documentId:'doc'}};
  const queue=bankMatchQueue([base,receipt,placement,pending,linked,ambiguous,stale,privateRow,missingRevision]);
  assert.deepEqual(queue.ready.map(r=>r.id),['payment','receipt-payment','placement']);
  assert.deepEqual(queue.pending.map(r=>r.id),['pending']);
  assert.deepEqual(queue.bulk.map(r=>r.id),['receipt-payment']);
  assert.deepEqual(bankLinkInput(base),{transactionId:'payment',reviewVersion:2,documentId:'doc',documentRevision:'rev'});
  assert.equal(bankLinkInput(pending),null);
  assert.equal(bankLinkInput(stale),null);
});

import {bankIdentity,bankFromWorkbookFormat,bankIdentities} from '../src/shared/ui/bankIdentity.ts';
test('bank badges use an allowlisted code and only approved import formats',()=>{
  assert.equal(bankFromWorkbookFormat('skandia-v1'),'skandia');
  for(const value of ['swedbank-v1','nordea-v1','Skandia.xlsx',null,undefined])assert.equal(bankFromWorkbookFormat(value),'unknown');
  assert.equal(bankIdentity('swedbank'),'swedbank');
  for(const value of ['constructor','__proto__','Skandia','Swedbank AB',null,undefined])assert.equal(bankIdentity(value),'unknown');
  assert.ok(Object.keys(bankIdentities).length>=19);
});

import {readFileSync,existsSync} from 'node:fs';
test('all known bank identities have an approved local artwork file and explicit component import',()=>{
  const root=new URL('../src/shared/assets/banks/',import.meta.url);
  const assets=JSON.parse(readFileSync(new URL('manifest.json',root),'utf8'));
  const component=readFileSync(new URL('../src/shared/ui/BankSourceIcon.tsx',import.meta.url),'utf8');
  for(const key of Object.keys(bankIdentities).filter(k=>k!=='unknown')){
    const active=assets.filter(a=>a.bank===key&&a.active);
    assert.equal(active.length,1);
    assert.equal(active[0].usageReview,'owner-confirmed-approval');
    assert.ok(existsSync(new URL(active[0].file,root)));
    assert.ok(component.includes('/banks/'+active[0].file+"'"));
  }
});

import {documentBankRows} from '../src/features/documents/documentBankEvidence.ts';
test('document match read model uses current revision and retains stale links across months',()=>{
  const doc={id:'doc',revision:'current'};
  const row=(id,state,revision,documentId='doc')=>({id,bookingDate:'2024-06-01',documentMatch:{state,documentId,documentRevision:revision}});
  const found=documentBankRows([row('a','linked','current'),row('b','linked','old'),row('c','suggested','old'),
    row('d','suggested','current'),row('e','linked','current','other'),row('f','stale','old')],doc);
  assert.deepEqual(found.map(r=>[r.id,r.documentMatch.state]),[['a','linked'],['b','stale'],['d','suggested'],['f','stale']]);
});

import {bankReconciliationSources,linkedProgress} from '../src/features/bank/bankReconciliationView.ts';
test('bank reconciliation keeps separate source counts and neutral fallback',()=>{
  const month={month:'2024-05',transactionCount:4,confirmedCount:3,confirmedAmount:100,linkedCount:2,linkedAmount:75,banks:[
    {bankSource:'skandia',transactionCount:2,confirmedCount:2,confirmedAmount:75,linkedCount:2,linkedAmount:75},
    {bankSource:'unknown',transactionCount:2,confirmedCount:1,confirmedAmount:25,linkedCount:0,linkedAmount:0}]};
  assert.equal(bankReconciliationSources(month).length,2);
  assert.equal(bankReconciliationSources({...month,banks:null})[0].bankSource,'unknown');
  assert.equal(linkedProgress(4,3),75);assert.equal(linkedProgress(0,0),0);assert.equal(linkedProgress(1,2),100);
});

test('removing a document bank link uses a distinct destructive action',()=>{
  const view=readFileSync(new URL('../src/features/documents/DocumentBankEvidence.tsx',import.meta.url),'utf8');
  const css=readFileSync(new URL('../src/features/documents/accountingDocuments.css',import.meta.url),'utf8');
  assert.ok(view.includes('className="taxora-doc-primary taxora-doc-danger taxora-match-remove"'));
  assert.ok(view.includes('onClick={()=>void act(row,true)}>Ta bort koppling'));
  assert.match(css,/\.taxora-doc-primary\.taxora-doc-danger\{background:#b91c1c;border-color:#b91c1c;color:#fff\}/);
});


import {DecisionState,selectDecisionDocuments,parseDecisionOverview,summarizeDecisions} from '../src/features/customer-portal/expenseDecisionView.ts';
const decisionId=n=>'00000000-0000-4000-8000-'+String(n).padStart(12,'0');
const decisionDoc=(n,extra={})=>({id:decisionId(n),revision:decisionId(n+100),kind:'receipt',month:'2026-12',
  analysisState:'sorted',status:'needs_review',fileName:'receipt.pdf',supplier:'Supplier '+n,...extra});
const decisionRow=(d,state,extra={})=>({documentId:d.id,documentRevision:d.revision,state,issues:[],
  journalEntryId:null,registrationNumber:null,reversalId:null,replacementId:null,...extra});
test('expense decisions select only current month receipt and invoice documents, fail closed on missing revisions',()=>{
  const docs=[decisionDoc(1),decisionDoc(2,{kind:'invoice'}),decisionDoc(3,{month:'2026-11'}),
    decisionDoc(4,{kind:'other'}),decisionDoc(5,{incomeStatementJson:'{}'}),decisionDoc(6,{status:'excluded'})];
  const selected=selectDecisionDocuments(docs,'2026-12');
  assert.deepEqual(selected.map(d=>d.id),[decisionId(1),decisionId(2)]);
  assert.deepEqual(selectDecisionDocuments([...docs,decisionDoc(7,{revision:undefined})],'2026-12'),[]);
  assert.deepEqual(selectDecisionDocuments([docs[0],docs[0]],'2026-12'),[]);
});
test('expense decisions preserve historical journal identity and separate system issues from document review',()=>{
  const selected=selectDecisionDocuments([1,2,3,4,5,6].map(n=>decisionDoc(n)),'2026-12');
  const shared={kind:1,scopeId:decisionId(900)};
  const raw={items:[
    decisionRow(selected[0],DecisionState.Booked,{documentRevision:decisionId(800),journalEntryId:decisionId(700),registrationNumber:12}),
    decisionRow(selected[1],DecisionState.Reversed,{journalEntryId:decisionId(701),registrationNumber:13,reversalId:decisionId(702)}),
    decisionRow(selected[2],DecisionState.SystemReview),
    decisionRow(selected[3],DecisionState.OutsidePilot),
    decisionRow(selected[4],DecisionState.DocumentReview),
    decisionRow(selected[5],DecisionState.PreviewReady)],sharedSetup:[shared,shared]};
  const parsed=parseDecisionOverview(raw,selected);
  assert.deepEqual(summarizeDecisions(parsed),{booked:1,reversed:1,processing:0,waiting:0,review:1,system:2,preview:1,sharedSetup:1});
  assert.throws(()=>parseDecisionOverview({...raw,items:raw.items.slice(1)},selected));
  assert.throws(()=>parseDecisionOverview({...raw,items:[...raw.items.slice(0,-1),raw.items[0]]},selected));
  assert.throws(()=>parseDecisionOverview({...raw,items:raw.items.map((row,i)=>i===4?{...row,documentRevision:decisionId(999)}:row)},selected));
  assert.throws(()=>parseDecisionOverview({...raw,items:raw.items.map((row,i)=>i===0?{...row,journalEntryId:null}:row)},selected));
  assert.throws(()=>parseDecisionOverview({...raw,items:raw.items.map((row,i)=>i===4?{...row,state:999}:row)},selected));
  assert.throws(()=>parseDecisionOverview({...raw,items:raw.items.map((row,i)=>i===4?{...row,state:DecisionState.Unavailable}:row)},selected));
});
