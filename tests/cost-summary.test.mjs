import { test } from 'node:test';
import assert from 'node:assert/strict';
import { costSummary, isCostDocument, formatDocumentDate, formatDocumentAmount } from '../src/costSummary.ts';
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
