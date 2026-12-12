import test from 'node:test';
import assert from 'node:assert/strict';
import { excludeDocument, restoreDocument, getDocumentPaymentDetails, saveDocumentPayment, undoDocumentPayment, getMonthlyPaymentProposals, confirmMonthlyPaymentProposals } from '../src/features/documents/accountingDocumentsApi.ts';

test('document undo uses server exclusion revision and CSRF', async () => {
  const original=globalThis.fetch;
  const calls=[];
  globalThis.fetch=async (url,options)=>{
    calls.push({url,options});
    if(url==='/api/auth/csrf')return Response.json({token:'csrf-token'});
    if(options.method==='DELETE')return new Response(null,{status:204,headers:{'X-Taxora-Excluded-Revision':'revision-1'}});
    return new Response(null,{status:204});
  };
  try{
    const revision=await excludeDocument('doc/1');
    assert.equal(revision,'revision-1');
    await restoreDocument('doc/1',revision);
    assert.equal(calls[3].url,'/api/accounting-documents/doc%2F1/restore');
    assert.equal(calls[3].options.method,'POST');
    assert.equal(calls[3].options.headers['X-Taxora-CSRF'],'csrf-token');
    assert.deepEqual(JSON.parse(calls[3].options.body),{revision:'revision-1'});
  }finally{globalThis.fetch=original;}
});

test('unsupported exclusions have no undo token; conflicts surface to user',async()=>{
  const original=globalThis.fetch;
  globalThis.fetch=async(url,options)=>{
    if(url==='/api/auth/csrf')return Response.json({token:'csrf-token'});
    if(options.method==='DELETE')return new Response(null,{status:204});
    return Response.json({message:'Underlaget kan inte återställas.'},{status:409});
  };
  try{
    assert.equal(await excludeDocument('doc'),null);
    await assert.rejects(restoreDocument('doc','stale'),/Underlaget kan inte återställas/);
  }finally{globalThis.fetch=original;}
});

test('payment disclosure requests current revision without a write or csrf request',async()=>{
  const original=globalThis.fetch;
  const calls=[];
  globalThis.fetch=async(url,options)=>{
    calls.push({url,options});
    return Response.json({revision:'r/1',kind:'suggested',paymentDate:'2026-12-05',amount:100});
  };
  try{
    const controller=new AbortController();
    const result=await getDocumentPaymentDetails('doc/1','r/1',controller.signal);
    assert.equal(result.kind,'suggested');
    assert.equal(calls.length,1);
    assert.equal(calls[0].url,'/api/accounting-documents/doc%2F1/payment-details?revision=r%2F1');
    assert.equal(calls[0].options.method,undefined);
    assert.equal(calls[0].options.credentials,'include');
    assert.equal(calls[0].options.cache,'no-store');
    assert.equal(calls[0].options.signal,controller.signal);
  }finally{globalThis.fetch=original;}
});

test('payment registration, replacement and undo use explicit intent, revision and CSRF',async()=>{
  const original=globalThis.fetch; const calls=[];
  globalThis.fetch=async(url,options)=>{calls.push({url,options});return url==='/api/auth/csrf'?Response.json({token:'csrf-token'}):new Response(null,{status:204});};
  try{
    await saveDocumentPayment('doc/1',{revision:'r1',paymentDate:'2026-12-05',amount:4500});
    await saveDocumentPayment('doc/1',{revision:'r1',paymentDate:'2026-12-06',amount:4500,replaceAllocationId:'a1'});
    await undoDocumentPayment('doc/1','r1','a2');
    assert.equal(calls[1].url,'/api/accounting-documents/doc%2F1/payment-details');
    assert.equal(calls[1].options.headers['X-Taxora-CSRF'],'csrf-token');
    assert.deepEqual(JSON.parse(calls[1].options.body),{revision:'r1',paymentDate:'2026-12-05',amount:4500,confirmed:true});
    assert.equal(JSON.parse(calls[3].options.body).replaceAllocationId,'a1');
    assert.equal(calls[5].url,'/api/accounting-documents/doc%2F1/payment-details/undo');
    assert.deepEqual(JSON.parse(calls[5].options.body),{revision:'r1',allocationId:'a2',confirmed:true});
  }finally{globalThis.fetch=original;}
});

test('monthly payment confirmation transmits only selected exact proposals and csrf',async()=>{
 const original=globalThis.fetch; const calls=[];
 const item={documentId:'d',revision:'r',name:'Workshop',paymentDate:'2026-12-05',amount:4500};
 globalThis.fetch=async(url,options)=>{calls.push({url,options});return Response.json(url==='/api/auth/csrf'?{token:'csrf-token'}:options.method==='POST'?{count:1}:{available:true,items:[item]});};
 try{
  assert.deepEqual((await getMonthlyPaymentProposals('2026-12')).items,[item]);
  assert.equal((await confirmMonthlyPaymentProposals('2026-12',[item])).count,1);
  assert.equal(calls[0].url,'/api/accounting-documents/payment-proposals?month=2026-12-01');
  assert.equal(calls[2].options.headers['X-Taxora-CSRF'],'csrf-token');
  assert.deepEqual(JSON.parse(calls[2].options.body),{month:'2026-12-01',items:[{documentId:'d',revision:'r',paymentDate:'2026-12-05',amount:4500}],confirmed:true});
 }finally{globalThis.fetch=original;}
});
