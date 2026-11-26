import { deflateSync } from 'node:zlib';
import { writeFileSync, cpSync, mkdirSync, rmSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
const dir = fileURLToPath(new URL('../public/', import.meta.url));
function crc32(bytes) {
  let crc = 0xffffffff;
  for (const byte of bytes) {
    crc ^= byte;
    for (let i=0;i<8;i++) crc = (crc >>> 1) ^ ((crc & 1) ? 0xedb88320 : 0);
  }
  return (crc ^ 0xffffffff) >>> 0;
}
function chunk(name, data) {
  const tag = Buffer.from(name);
  const body = Buffer.concat([tag,data]);
  const len = Buffer.alloc(4), crc = Buffer.alloc(4);
  len.writeUInt32BE(data.length); crc.writeUInt32BE(crc32(body));
  return Buffer.concat([len,body,crc]);
}
function dist(x,y,ax,ay,bx,by) {
  const dx=bx-ax,dy=by-ay;
  const t=Math.max(0,Math.min(1,((x-ax)*dx+(y-ay)*dy)/(dx*dx+dy*dy)));
  return Math.hypot(x-ax-t*dx,y-ay-t*dy);
}
function icon(size, maskable=false) {
  const raw=Buffer.alloc(size*(size*3+1));
  const scale=maskable ? 0.65 : 1;
  for(let y=0;y<size;y++) for(let x=0;x<size;x++) {
    let r=0,g=0,b=0;
    for(let sy=0;sy<4;sy++) for(let sx=0;sx<4;sx++) {
      const px=((x+(sx+.5)/4)*100/size-50)/scale+43;
      const py=((y+(sy+.5)/4)*100/size-50)/scale+32;
      const c=dist(px,py,13,51,34,13)<=13?[12,35,68]:dist(px,py,51,51,72,13)<=13?[246,200,68]:[255,255,255];
      r+=c[0];g+=c[1];b+=c[2];
    }
    const p=y*(size*3+1)+1+x*3;
    raw[p]=Math.round(r/16);raw[p+1]=Math.round(g/16);raw[p+2]=Math.round(b/16);
  }
  const header=Buffer.alloc(13);
  header.writeUInt32BE(size);header.writeUInt32BE(size,4);header[8]=8;header[9]=2;
  return Buffer.concat([Buffer.from([137,80,78,71,13,10,26,10]),chunk('IHDR',header),chunk('IDAT',deflateSync(raw)),chunk('IEND',Buffer.alloc(0))]);
}
for(const [name,size,mask] of [['taxora-192.png',192,false],['taxora-512.png',512,false],['taxora-maskable-512.png',512,true],['apple-touch-icon.png',180,false]]) {
  writeFileSync(dir+name,icon(size,mask));
}

// PDF.js assets are generated from the pinned local package, never fetched from a CDN.
const pdfAssets = new URL('../public/pdfjs-assets/', import.meta.url);
rmSync(pdfAssets, { recursive: true, force: true });
mkdirSync(pdfAssets, { recursive: true });
for (const name of ['cmaps', 'standard_fonts', 'wasm', 'iccs']) {
  cpSync(new URL('../node_modules/pdfjs-dist/' + name, import.meta.url), new URL(name, pdfAssets), { recursive: true });
}
cpSync(new URL('../node_modules/pdfjs-dist/LICENSE', import.meta.url), new URL('LICENSE', pdfAssets));
