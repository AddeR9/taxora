import test from 'node:test';
import assert from 'node:assert/strict';
import { excludeDocument, restoreDocument } from '../src/accountingDocumentsApi.ts';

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
