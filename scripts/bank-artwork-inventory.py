import base64, json, concurrent.futures, io, re, urllib.request, urllib.parse
from html.parser import HTMLParser
from PIL import Image
from xml.etree import ElementTree as ET

sites={
'skandia':'https://www.skandia.se/',
'swedbank':'https://www.swedbank.se/',
'sparbankerna':'https://www.sparbankerna.se/',
'nordea':'https://www.nordea.se/',
'seb':'https://seb.se/',
'handelsbanken':'https://www.handelsbanken.se/',
'lansforsakringar':'https://www.lansforsakringar.se/',
'danskebank':'https://danskebank.se/',
'icabanken':'https://www.icabanken.se/',
'alandsbanken':'https://www.alandsbanken.se/',
'sparbankensyd':'https://www.sparbankensyd.se/',
'forex':'https://www.forex.se/',
'northmill':'https://www.northmill.com/se/',
'marginalen':'https://www.marginalen.se/',
'resurs':'https://www.resursbank.se/',
'revolut':'https://www.revolut.com/sv-SE/',
'dnb':'https://www.dnb.se/',
'ekobanken':'https://www.ekobanken.se/',
'lunar':'https://www.lunar.app/se'
}
class Links(HTMLParser):
    def __init__(self):
        super().__init__();self.icons=[]
    def handle_starttag(self,tag,attrs):
        if tag!='link':return
        a=dict(attrs);rel=a.get('rel','').lower();href=a.get('href')
        if href and ('icon' in rel or 'apple-touch-icon' in rel) and 'mask-icon' not in rel:
            self.icons.append((href,a.get('sizes',''),rel,a.get('type','')))
def get(url,limit):
    req=urllib.request.Request(url,headers={'User-Agent':'Mozilla/5.0 (compatible; Taxora artwork inventory/1.0)','Accept':'*/*'})
    with urllib.request.urlopen(req,timeout=10) as r:
        if not r.url.startswith('https://'):raise ValueError('not https')
        b=r.read(limit+1)
        if len(b)>limit:raise ValueError('size limit')
        return r.url,b
def normalize(b):
    if re.match(br'^\s*(?:<\?xml[^>]*>\s*)?<svg\b',b,re.I):
        if b'<!DOCTYPE' in b.upper():raise ValueError('doctype')
        root=ET.fromstring(b)
        for e in root.iter():
            if e.tag.split('}')[-1] in ('script','foreignObject','iframe','image','a','style','animate','set'):raise ValueError('unsafe svg')
            for k,v in e.attrib.items():
                k=k.split('}')[-1].lower()
                if k.startswith('on') or (k=='href' and not v.startswith('#')) or re.search(r'url\(\s*[^#]',v,re.I):raise ValueError('unsafe attribute')
        return 'svg',b
    image=Image.open(io.BytesIO(b))
    if image.width*image.height>1000000:raise ValueError('large image')
    if image.format=='ICO':
        sizes=sorted(image.ico.sizes(),key=lambda s:abs(s[0]-64))
        image=image.ico.getimage(sizes[0])
    if min(image.size)<16:raise ValueError('tiny icon')
    if image.format=='PNG' and len(b)<=60000:return 'png',b
    image=image.convert('RGBA')
    out=io.BytesIO();image.save(out,format='PNG',optimize=True)
    return 'png',out.getvalue()
def collect(k,site):
    try:
        final,html=get(site,2000000)
        p=Links();p.feed(html.decode('utf-8','replace'))
        def score(item):
            href,sizes,rel,t=item
            if 'svg' in href.lower() or 'svg' in t:return 0
            return 1+abs(int(re.search(r'\d+',sizes).group())-64)/100 if re.search(r'\d+',sizes) else 3
        urls=[urllib.parse.urljoin(final,x[0]) for x in sorted(p.icons,key=score)]
        urls.append(urllib.parse.urljoin(final,'/favicon.ico'))
        for url in dict.fromkeys(urls):
            if not url.startswith('https://'):continue
            try:
                source,b=get(url,300000)
                ext,data=normalize(b)
                if len(data)>60000:continue
                return dict(key=k,site=site,source=source,ext=ext,data=base64.b64encode(data).decode())
            except Exception:continue
        return dict(key=k,error='no usable site icon')
    except Exception as e:return dict(key=k,error=str(e))
import zipfile
packages={
'revolut':'https://developer.revolut.com/assets/oba/Main%28Retail%29-Logo-package.zip',
'swedbank-symbol':'https://www.swedbank.com/content/dam/swedbank/brand-manager/downloads/logotypes/The-Symbol-our-collaboration-logotype/The-Symbol_Collaboration-logotype.zip'
}
for key,url in packages.items():
    try:
        final,raw=get(url,30000000)
        with zipfile.ZipFile(io.BytesIO(raw)) as z:
            files=[i for i in z.infolist() if not i.is_dir() and '__MACOSX' not in i.filename and not i.filename.rsplit('/',1)[-1].startswith('.') and i.filename.lower().endswith(('.svg','.png')) and i.file_size<300000]
            print('PACKAGE_FILES '+key+' '+json.dumps([i.filename for i in files]),flush=True)
            selected=0
            for i in sorted(files,key=lambda i:('icon' not in i.filename.lower() if key=='revolut' else 'symbol' not in i.filename.lower(),'white' in i.filename.lower() or 'negative' in i.filename.lower(),not i.filename.lower().endswith('.svg'),i.file_size)):
                if key=='revolut' and 'icon' not in i.filename.lower():continue
                try:
                    raw_image=z.read(i)
                    if i.filename.lower().endswith('.png'):
                        im=Image.open(io.BytesIO(raw_image))
                        if im.width*im.height>25000000:raise ValueError('image too large')
                        im=im.convert('RGBA');im.thumbnail((128,128),Image.Resampling.LANCZOS)
                        out=io.BytesIO();im.save(out,format='PNG',optimize=True)
                        ext,data='png',out.getvalue()
                    else:
                        ext,data=normalize(raw_image)
                    if len(data)>60000:continue
                    print('BANK_ASSET '+json.dumps(dict(key=key,site=url,source=final,member=i.filename,ext=ext,data=base64.b64encode(data).decode()),separators=(',',':'),ensure_ascii=True),flush=True)
                    selected+=1
                    if selected==2:break
                except Exception as e:print('PACKAGE_SKIP '+key+' '+i.filename+' '+str(e),flush=True)
    except Exception as e:print('BANK_ASSET '+json.dumps(dict(key=key,error=str(e))),flush=True)
