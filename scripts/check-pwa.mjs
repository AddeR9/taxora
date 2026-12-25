import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { runInNewContext } from 'node:vm';
const manifest=JSON.parse(readFileSync('dist/manifest.webmanifest','utf8'));
assert.equal(manifest.start_url,'/portal');
assert.equal(manifest.display,'standalone');
const staging=JSON.parse(readFileSync('dist/staging.webmanifest','utf8'));
assert.deepEqual(staging,{...manifest,start_url:'/install.html'});
const install=readFileSync('dist/install.html','utf8');
assert.ok(install.includes('href="/manifest.webmanifest"'));
assert.ok(install.includes("register('/sw.js?rev=monthly-2'"));
assert.ok(install.includes("location.replace('/portal')"));
assert.ok(!install.includes('/api/'));
for(const icon of manifest.icons.filter(i=>i.type==='image/png').concat({src:'/apple-touch-icon.png',sizes:'180x180'})){
 const b=readFileSync('dist'+icon.src);
 assert.equal(b.subarray(0,8).toString('hex'),'89504e470d0a1a0a');
 const [w,h]=icon.sizes.split('x').map(Number);
 assert.equal(b.readUInt32BE(16),w);assert.equal(b.readUInt32BE(20),h);
}
const handlers={};
const self={location:{origin:'https://taxora.test'},addEventListener:(name,fn)=>handlers[name]=fn};
runInNewContext(readFileSync('dist/sw.js','utf8'),{self,URL,Response,fetch:()=>Promise.reject(new Error('offline'))});
for(const [path,method,mode] of [['/api/auth/me','GET','navigate'],['/api/reports','GET','cors'],['/portal','POST','navigate'],['/assets/app.js','GET','cors']]){
 let intercepted=false;handlers.fetch({request:{url:'https://taxora.test'+path,method,mode},respondWith:()=>intercepted=true});assert.equal(intercepted,false);
}
let response;handlers.fetch({request:{url:'https://taxora.test/portal',method:'GET',mode:'navigate'},respondWith:p=>response=p});
assert.equal((await response).status,503);
console.log('PWA manifest, PNG dimensions, API bypass and offline navigation verified.');

let notification;
self.registration={showNotification:(title,options)=>{notification={title,...options};return Promise.resolve();}};
let push;
handlers.push({data:{json:()=>({agencyName:'Exempel Redovisning AB',monthLabel:'november 2026',month:'2026-11'})},waitUntil:p=>push=p});
await push;
assert.equal(notification.title,'Påminnelse från Exempel Redovisning AB');
assert.ok(notification.body.includes('november 2026'));
assert.equal(notification.tag,'agency-reminder-2026-11');
assert.equal(notification.icon,'/taxora-192.png');
handlers.push({data:{json:()=>{throw new Error('legacy');}},waitUntil:p=>push=p});
await push;
assert.equal(notification.title,'Taxora');
console.log('Monthly push notification and legacy fallback verified.');

handlers.push({data:{json:()=>({type:'placement_ready',noticeId:'00000000-0000-0000-0000-000000000001'})},waitUntil:p=>push=p});
await push;
assert.equal(notification.title,'Underlag väntar på ditt godkännande');
assert.equal(notification.tag,'placement-ready');
assert.ok(!/\d/.test(notification.body),'placement push shows no amounts or identifiers');

handlers.push({data:{json:()=>({type:'action_needed',noticeId:'00000000-0000-0000-0000-000000000002'})},waitUntil:p=>push=p});
await push;
assert.equal(notification.title,'Taxora behöver en ny fil från dig');
assert.ok(!/\d/.test(notification.body),'action push shows no file names or identifiers');

handlers.push({data:{json:()=>JSON.stringify({agencyName:'Byrå AB',monthLabel:'november 2026',month:'2026-11'})},waitUntil:p=>push=p});
await push;
assert.equal(notification.title,'Påminnelse från Byrå AB');
