from pathlib import Path
import os,sys,time,hashlib,subprocess,socket,http.client,tempfile,json
from urllib.parse import urlsplit
root=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(root/'testdeps'))
from PIL import Image
import pillow_heif,zxingcpp
os.environ.setdefault("PLAYWRIGHT_BROWSERS_PATH",str(root/'testdeps'/'browsers'))
from playwright.sync_api import sync_playwright
pillow_heif.register_heif_opener()
def sha(path):
    with path.open('rb') as f:return hashlib.file_digest(f,'sha256').hexdigest()
def wait(test):
    for _ in range(120):
        if test():return
        time.sleep(.1)
    raise RuntimeError('Timeout')
def call(path,method='GET',headers={},body=None):
    c=http.client.HTTPConnection(host,timeout=5)
    c.request(method,path,body,{'Origin':'http://'+host,**headers})
    r=c.getresponse()
    return r.status,r.read()
def begin(name,ident,size):
    status,data=call('/begin','POST',{**auth,'X-Name':name,'X-Id':ident,'X-Size':str(size)})
    assert status==200,(status,data)
    return json.loads(data)
def partial(name):
    ident=os.urandom(16).hex()
    begin(name,ident,800000+300)
    headers={**auth,'X-Id':ident,'X-Offset':'0'}
    assert call('/upload','POST',headers,b'abc'*100)[0]==200
    s=socket.create_connection(('127.0.0.1',port))
    s.sendall(f'POST /upload HTTP/1.1\r\nHost: {host}\r\nOrigin: http://{host}\r\nX-Key: {key}\r\nX-Id: {ident}\r\nContent-Length: 800000\r\nX-Offset: 300\r\n\r\n'.encode()+bytes(10000))
    time.sleep(.25)
    return s,ident
os.chdir(tempfile.mkdtemp(dir=root,prefix='run-'))
print(Path.cwd(),flush=True)
samples=Path('samples');samples.mkdir()
img=Image.effect_mandelbrot((720,480),(-2,-1,1,1),80).convert('RGB')
for n in ['ساحل.jpg','image.heic','گزارش.pdf']:img.save(samples/n)
with (samples/'large.bin').open('wb') as f:
    for i in range(128): f.write(os.urandom(1024**2))
    if '--big' in sys.argv:
        f.seek(2**31+65535);f.write(b'final')
import imageio_ffmpeg
subprocess.run([imageio_ffmpeg.get_ffmpeg_exe(),'-loglevel','error','-f','lavfi','-i','testsrc2=size=1280x720:rate=30','-t','14','-threads','3','-c:v','libx264','-preset','ultrafast','-crf','15','samples/movie.mp4'],check=True)
files=sorted(samples.iterdir())
proc=subprocess.Popen([root/'tests/Harness.exe'])
try:
    wait(lambda:Path('url').exists())
    url=Path('url').read_text()
    host=urlsplit(url).netloc;port=urlsplit(url).port
    assert zxingcpp.read_barcode(Image.open('scan.png')).text==url
    assert call('/state')[0]==403 and call('/upload','POST')[0]==403 and call('/d/test')[0]==403
    print('QR and access checks OK')
    with sync_playwright() as pw:
        browser=pw.webkit.launch(headless=True)
        print(browser.version)
        page=browser.new_page(viewport={'width':390,'height':844},has_touch=True,is_mobile=True)
        page.set_default_timeout(10000)
        page.on('pageerror',lambda e:print(e))
        page.goto(url)
        page.locator('#pin').filter(has_text=__import__('re').compile('[0-9]{6}')).wait_for()
        wait(lambda:Path('code').exists())
        assert page.locator('#pin').inner_text()==Path('code').read_text()
        key=page.evaluate("sessionStorage.getItem('key')")
        auth={'X-Key':key}
        assert call('/upload','POST',auth)[0]==403
        assert call('/pair','POST',{'X-Pair':urlsplit(url).fragment})[0]==403
        Path('yes').touch()
        page.wait_for_selector('#list button')
        assert call('/ticket','POST',{**auth,'X-Id':'other'})[0]==404
        assert call('/begin','POST',{**auth,'X-Name':'..%2Fbad','X-Id':'0'*32,'X-Size':'0'})[0]==400
        assert begin('huge','a'*32,2147483649)['offset']==0
        print('PIN, replay, traversal, size and selection OK')
        page.screenshot(path='mobile.png',full_page=True)
        page.set_input_files('#pick',[str(x.resolve()) for x in files])
        start=time.monotonic()
        page.click('#send')
        page.locator('#pick:enabled').wait_for(state='attached',timeout=300000)
        print(page.locator('#uploads').inner_text())
        print('Upload elapsed',time.monotonic()-start)
        hashes=[]
        for f in reversed(files):
            page.wait_for_timeout(1100)
            assert sha(f)==sha(Path('received')/f.name)
            t=time.monotonic()
            with page.expect_download() as d:
                page.locator('#list .row').filter(has_text=f.name).locator('button').click()
            dest=Path('download')/f.name
            print('download',f.name,d.value.failure())
            print('elapsed',time.monotonic()-t)
            d.value.save_as(dest)
            assert d.value.suggested_filename==f.name and sha(dest)==sha(f)
            hashes.append([f.name,f.stat().st_size,sha(f),sha(Path('received')/f.name),sha(dest)])
            print(f.name,'OK')
        Path('hashes.json').write_text(json.dumps(hashes,ensure_ascii=False,indent=2),encoding='utf8')
        # Drop a request after the first committed block, keeping the same tab.
        page.evaluate("""() => {
            window.offsets=[];
            const Native=window.XMLHttpRequest;
            window.XMLHttpRequest=class extends Native {
                setRequestHeader(k,v){
                    if(k==='X-Offset')offsets.push(Number(v));
                    super.setRequestHeader(k,v);
                }
                send(data) {
                    if(offsets.length===2) {
                        this.dispatchEvent(new Event('error'));
                        this.dispatchEvent(new Event('loadend'));
                    } else super.send(data);
                }
            };
        }""")
        import shutil
        shutil.copyfile(samples/'movie.mp4','retry.mp4')
        page.set_input_files('#pick',str(Path('retry.mp4').resolve()))
        page.click('#send')
        page.locator('#uploads small').last.filter(has_text='ذخیره شد').wait_for(timeout=20000)
        print('Browser retry offsets',page.evaluate('window.offsets'))
        assert page.evaluate('window.offsets')[:3]==[0,16777216,16777216]
        assert sha(Path('received/retry.mp4'))==sha(samples/'movie.mp4')
        page.reload()
        page.wait_for_selector('#list button')
        print('Session reload OK')
        target=Path('received')/'ساحل.jpg'
        target.write_bytes(b'original')
        page.set_input_files('#pick',str((samples/target.name).resolve()))
        page.click('#send')
        page.locator('#uploads small').last.filter(has_text='هم‌نام').wait_for()
        print(page.locator('#uploads small').last.inner_text())
        assert target.read_bytes()==b'original' and 'هم‌نام' in page.locator('#uploads small').last.inner_text()
        def large():
            return next(x for x in json.loads(call('/state',headers=auth)[1])['files'] if x['name']=='large.bin')
        ticket=json.loads(call('/ticket','POST',{**auth,'X-Id':large()['id']})[1])['url']
        c=http.client.HTTPConnection(host,timeout=5)
        c.request('GET',ticket)
        r=c.getresponse()
        assert r.status==200 and len(r.read(1024))==1024
        r.close();c.close()
        wait(lambda:'ناقص' in large()['status'])
        assert call(ticket)[0]==403
        print('Download interruption and ticket replay OK')
        assert call(ticket,headers={'Range':'bytes=50000-59999'})==(206,(samples/'large.bin').open('rb').read(60000)[50000:])
        s,ident=partial('lost.bin');s.close()
        time.sleep(.5)
        assert begin('lost.bin',ident,800300)['offset']==300
        assert not Path('received/lost.bin').exists()
        assert call('/upload','POST',{**auth,'X-Id':ident,'X-Offset':'300'},bytes(800000))[0]==200
        assert Path('received/lost.bin').read_bytes()==b'abc'*100+bytes(800000)
        assert begin('lost.bin',ident,800300)['done']
        print('Range and resume OK')
        s,_=partial('stop.bin')
        Path('stop').touch()
        proc.wait(8); s.close()
        assert not Path('received/stop.bin').exists() and not list(Path('received').glob('*.part'))
        try:call('/state',headers=auth);raise AssertionError()
        except OSError:pass
        browser.close()
        print('Conflict, interruption and revocation OK')
finally:
    Path('stop').touch()
    if Path('failure').exists():print(Path('failure').read_text())
    try:proc.wait(4)
    except subprocess.TimeoutExpired:proc.kill()
