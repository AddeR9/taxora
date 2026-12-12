import test from 'node:test';
import assert from 'node:assert/strict';
import {grossAllocation,invoiceLineLabel,validBusinessPercent,applyPreviousChoices} from '../src/features/documents/invoiceAllocationUi.ts';
test('unchecked rows become private only in confirmed allocation',()=>{
 assert.deepEqual(grossAllocation([{amount:249},{amount:249},{amount:195}],{0:'100',2:'50'}),{businessAmount:346.5,privateAmount:346.5,total:693});
});
test('signed rounding mirrors server half away from zero',()=>{
 assert.deepEqual(grossAllocation([{amount:10},{amount:-0.01}],{0:'100',1:'50'}),{businessAmount:9.99,privateAmount:0,total:9.99});
});
test('invalid input blocks summary',()=>{
 assert.equal(grossAllocation([{amount:100}],{0:'101'}),null);
 assert.equal(grossAllocation([{amount:null}],{}),null);
 assert.equal(validBusinessPercent(''),false);
});
test('known legacy labels display in Swedish without changing product names',()=>{
 assert.equal(invoiceLineLabel('Mobile subscription, 25 GB',0),'Mobilabonnemang 25 GB');
 assert.equal(invoiceLineLabel('Samsung Galaxy Flip6 device installment',0),'Samsung Galaxy Flip6 – delbetalning');
 assert.equal(invoiceLineLabel('Unrecognized product',0),'Unrecognized product');
});

test('previous choices fill only untouched rows, including private choices',()=>{
 assert.deepEqual(applyPreviousChoices({0:'50'},[{index:0,businessPercent:100},{index:1,businessPercent:0},{index:2,businessPercent:100}],4),{values:{0:'50',1:'0',2:'100'},applied:[1,2]});
});
test('new or invalid rows remain unresolved until confirmation',()=>{
 assert.deepEqual(applyPreviousChoices({},[{index:3,businessPercent:100},{index:0,businessPercent:101},{index:1,businessPercent:25}],3),{values:{1:'25'},applied:[1]});
});
