import { test } from 'node:test';
import assert from 'node:assert/strict';
import { costSummary, isCostDocument, isPrivateDocument, formatDocumentDate, formatDocumentAmount } from '../src/costSummary.ts';
const expense = (id, amount = 1024.02, extra = {}) => ({id,kind:'invoice',analysisState:'sorted',status:'needs_review',isExpenseCandidate:true,currency:'SEK',grossAmount:amount,supplier:'Test supplier',documentDate:'2024-05-02',...extra});
test('sum in cents, not floating point; include real explicit zero', () => {
  assert.equal(costSummary([expense('a',0.1),expense('b',0.2)]).total,0.3);
  assert.equal(costSummary([expense('a',0)]).total,0);
  assert.equal(costSummary([]).total,null);
});
test('unknown, foreign currency, missing amount, and pending do not become zero', () => {
  const result = costSummary([expense('a'),expense('b',20,{currency:'EUR'}),expense('c',null),expense('d',10,{isExpenseCandidate:false}),expense('e',50,{analysisState:'processing'})]);
  assert.equal(result.total,1024.02);
  assert.equal(result.omitted,2);
  assert.equal(result.unclassified,2);
  assert.equal(result.incomplete,true);
  assert.equal(costSummary([expense('x',10,{currency:'EUR'})]).total,null);
});
test('identical IDs counted once; possible same-day duplicates omitted, not deleted', () => {
  assert.equal(costSummary([expense('a'),expense('a')]).total,1024.02);
  const result = costSummary([expense('a'),expense('b')]);
  assert.equal(result.total,null);
  assert.equal(result.omitted,2);
  assert.equal(result.incomplete,true);
});
test('income, excluded, and unclassified never count as costs', () => {
  for (const extra of [{kind:'other'},{incomeStatementJson:'{}'},{analysisState:'income_review'},{analysisState:'manual_akarnet'},{status:'excluded'},{isExpenseCandidate:false}]) assert.equal(isCostDocument(expense('a',1,extra)),false);
});
test('Swedish date and currency presentation', () => {
  assert.equal(formatDocumentDate('2024-05-02'),'2 maj');
  assert.match(formatDocumentAmount(1024.02,'SEK'),/1\s024,02 kr/);
  assert.equal(formatDocumentAmount(2,'EUR'),'2,00 EUR');
});

const allocated = (id, businessAmount, privateAmount, extra = {}) => expense(id,1251,{
  isExpenseCandidate:false,
  invoiceAllocation:{allocation:{businessAmount,privateAmount}},
  ...extra
});
test('confirmed Comviq split uses only business gross share and resolves the summary', () => {
  const d=allocated('comviq',410,841);
  assert.equal(isCostDocument(d),true);
  assert.deepEqual(costSummary([d]),{total:410,included:1,omitted:0,unclassified:0,incomplete:false});
  assert.equal(costSummary([allocated('comviq',195,1056)]).total,195);
});
test('private confirmed documents resolve without counting original gross', () => {
  const d=allocated('private',0,1251);
  assert.equal(isPrivateDocument(d),true);
  assert.equal(isCostDocument(d),false);
  assert.equal(costSummary([d]).total,0);
  assert.equal(costSummary([d]).incomplete,false);
  assert.equal(costSummary([d,expense('other',10)]).total,10);
});
test('unconfirmed and inconsistent splits never fall back to full gross', () => {
  for (const d of [
    allocated('a',410,841,{invoiceAllocation:{allocation:null},isExpenseCandidate:true}),
    allocated('a',410,840,{isExpenseCandidate:true}),
    allocated('a',410,841,{analysisState:'processing'}),
    allocated('a',410,841,{currency:'EUR'}),
  ]) {
    assert.equal(isCostDocument(d),false);
    assert.equal(costSummary([d]).total,null);
    assert.equal(costSummary([d]).incomplete,true);
  }
});
test('possible duplicates use original invoice fingerprint even with different shares', () => {
  const result=costSummary([allocated('a',410,841),allocated('b',195,1056)]);
  assert.equal(result.total,null);
  assert.equal(result.omitted,2);
  assert.equal(result.incomplete,true);
  assert.equal(costSummary([allocated('a',410,841),allocated('b',0,1251)]).total,null);
});

const financing=(confirmed=true,extra={})=>expense('loan',5437,{isExpenseCandidate:false,financing:{confirmed,breakdown:{principal:4923.47,interest:394.12,fees:119,rounding:0.41,total:5437,costAmount:513.53}},...extra});
test('confirmed financing excludes principal from provisional monthly cost',()=>{
 assert.equal(costSummary([financing()]).total,513.53);
 assert.equal(costSummary([financing()]).incomplete,false);
 assert.equal(costSummary([financing(),expense('fuel',100)]).total,613.53);
});
test('unconfirmed and inconsistent financing never count gross even with expense flag',()=>{
 const d=financing(false,{isExpenseCandidate:true});
 assert.equal(costSummary([d]).total,null);
 assert.equal(costSummary([d]).incomplete,true);
 const inconsistent=financing(true);inconsistent.financing.breakdown.costAmount=500;
 assert.equal(costSummary([inconsistent]).total,null);
});
test('duplicate financing notices omitted by original gross fingerprint',()=>{
 assert.equal(costSummary([financing(),financing(true,{id:'duplicate'})]).total,null);
});

const leaseDoc=(confirmed,state='periodic')=>expense('lease',5050,{isExpenseCandidate:true,lease:{state,confirmed,breakdown:{periodicAmount:5000,fees:50,rounding:0,total:5050}}});
test('lease only included after explicit confirmation and valid total',()=>{
 assert.equal(costSummary([leaseDoc(true)]).total,5050);
 assert.equal(costSummary([leaseDoc(false)]).total,null);
 assert.equal(costSummary([leaseDoc(true,'special_review')]).total,null);
 const invalid=leaseDoc(true);invalid.lease.breakdown.total=6000;
 assert.equal(costSummary([invalid]).total,null);
});

import {bankCostView,outgoingTotal,searchBankRows} from '../src/bankCostView.ts';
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

import {visibleCostGroups,proposedReviews,reviewKey} from '../src/bankCostView.ts';
test('monthly view hides private and unknown, groups stations, preserves confirmed partial amount and excludes financing from bulk',()=>{
  const proposed={...bankRow('station',-125,'likely_business','fuel_or_vehicle_purchase'),review:{version:0,decision:'unreviewed',category:null,businessAmount:null}};
  const confirmed={...bankRow('wash',-100,'likely_business','car_wash','mixed'),review:{version:1,decision:'mixed',category:'car_wash',businessAmount:60}};
  const privateRow={...bankRow('removed',-80,'likely_business','fuel_or_vehicle_purchase','private'),review:{version:1,decision:'private',category:null,businessAmount:0}};
  const rows=[proposed,confirmed,privateRow,bankRow('ICA',-100,'likely_private'),bankRow('loan',-5000,'likely_business','financing')];
  assert.deepEqual(visibleCostGroups(rows).map(g=>[g.key,g.total]),[['car_wash',60],['fuel',125]]);
  assert.deepEqual(proposedReviews(rows).map(r=>[r.transactionId,r.category,r.businessAmount]),[['station','fuel',125]]);
  assert.equal(visibleCostGroups(rows,{[reviewKey(proposed)]:'car_wash'})[0].total,185);
});

test('server cost assessment is authoritative for the same document revision',()=>{
  const costAssessment={revision:'r1',isCost:true,isPrivate:false,isFinancing:false,isLease:false,allocation:null,financingCost:null,leaseCost:null,amount:410};
  const d=expense('server',1251,{revision:'r1',costAssessment,isExpenseCandidate:false});
  assert.equal(isCostDocument(d),true);
  assert.equal(costSummary([d]).total,410);
  assert.equal(costSummary([{...d,costAssessment:{...costAssessment,amount:null}}]).total,null);
  assert.equal(costSummary([{...d,costAssessment:{...costAssessment,isCost:false,amount:null}}]).total,null);
  assert.equal(costSummary([{...d,revision:'r2'}]).total,null);
  assert.equal(costSummary([{...d,costAssessment:null}]).total,null);
});

import {currentMonthlyCost} from '../src/costSummary.ts';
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

import {currentPortalAssessment,portalAssessmentLabels} from '../src/documentAssessmentView.ts';
test('all portals translate the same assessment without treating classification as review',()=>{
  const value={revision:'r1',costAssessment:{revision:'r1'},reviewState:'needs_review',assessment:{costCategory:'vehicle_insurance',classificationState:'identified'}};
  assert.deepEqual(portalAssessmentLabels(value),{category:'Bilförsäkring',classification:'Identifierad kostnadstyp',review:'Ej granskat'});
  assert.equal(currentPortalAssessment(value,'r1'),value);
  assert.equal(currentPortalAssessment(value,'r2'),null);
  assert.equal(currentPortalAssessment({...value,costAssessment:{revision:'r2'}},'r1'),null);
  assert.equal(portalAssessmentLabels({...value,reviewState:'posted'}).review,'Kontering godkänd');
});
