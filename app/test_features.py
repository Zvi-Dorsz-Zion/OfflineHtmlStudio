"""Exercise version 1.6 features on an emulator: library matching, ZIP names, full screen, updates and restarts.

Without arguments every part runs. Name parts (open, archive, screen, update) to run only them.
"""
import io
import re
import subprocess
import sys
import tempfile
import time
import xml.etree.ElementTree as ET
from pathlib import Path
from zipfile import ZipFile, ZipInfo

pkg="il.local.htmlstudio"
def adb(*args):
    return subprocess.check_output(["adb",*args]).decode("utf-8","replace").strip()
def nodes():
    adb("shell","uiautomator","dump","/sdcard/studio-features.xml")
    return list(ET.fromstring(adb("shell","cat","/sdcard/studio-features.xml")).iter("node"))
def find(text,click=False,tries=14):
    for _ in range(tries):
        try: tree=nodes()
        except (ET.ParseError,subprocess.CalledProcessError): tree=[]
        shown=[(n,[n.get(k) or "" for k in ("text","content-desc")]) for n in tree]
        hits=[n for n,values in shown if text in values] or [n for n,values in shown if any(text in v for v in values)]
        for n in hits:
            if click:
                x,y,r,b=map(int,re.findall(r"\d+",n.get("bounds")))
                adb("shell","input","tap",str((x+r)//2),str((y+b)//2)); time.sleep(.4)
            return n
        time.sleep(.4)
    raise AssertionError((text,[(n.get("text"),n.get("content-desc")) for n in tree]))
def tap(text): return find(text,True)
def push(name,data):
    source=Path(tempfile.mkdtemp())/"file"; source.write_bytes(data)
    path="/sdcard/Download/"+name
    adb("push",str(source),path)
    adb("shell","am","broadcast","-a","android.intent.action.MEDIA_SCANNER_SCAN_FILE","-d","file://"+path)
    for _ in range(20):
        for line in adb("shell","content","query","--uri","content://media/external/file","--projection","_id:_display_name").splitlines():
            if name in line: return "content://media/external/file/"+re.search(r"_id=(\d+)",line)[1]
        time.sleep(.4)
    raise AssertionError("Missing media entry for "+name)
def view(uri,mime): adb("shell","am","start","-f","1","-a","android.intent.action.VIEW","-d",uri,"-t",mime,"-n",pkg+"/.MainActivity")

def page(title):
    return ("""<!doctype html><meta charset=utf-8><meta name=viewport content="width=device-width"><title>x</title><link rel=stylesheet href=style.css>
<script src="https://cdn.jsdelivr.net/npm/chart.js"></script><script src="https://code.jquery.com/jquery-3.6.0.min.js"></script>
<script src="https://cdn.jsdelivr.net/npm/not-bundled"></script>
<p id=a></p><p id=b></p><input id=c><script>a.textContent='%s '+(window.Chart?'CHART-'+Chart.version:'NOCHART')+' '+(window.jQuery?'JQ-'+jQuery.fn.jquery:'NOJQ');
localStorage.first=localStorage.first||'%s';b.textContent='SAVED-BY-'+localStorage.first;</script>""" % (title,title)).encode()
one=push("FeatureOne.html",page("ONE")); two=push("FeatureTwo.html",page("TWO"))
buffer=io.BytesIO()
with ZipFile(buffer,"w") as z:
    class Raw(ZipInfo):  # A name in the Hebrew DOS code page, without the UTF-8 flag, as Explorer writes it
        def _encodeFilenameFlags(self): return self.raw,0
    def write(name,data):
        item=Raw("x"); item.raw=name; z.writestr(item,data)
    write(b"index.html","""<!doctype html><meta charset=utf-8><meta name=viewport content="width=device-width"><p id=a></p><p id=b></p>
<script src="תמונות/קוד.js"></script><script>(async()=>{let s='RANGE';for(const q of ['0-99','600-699','950-','-100']){try{const r=await fetch('data.bin',{headers:{Range:'bytes='+q}});const v=new Uint8Array(await r.arrayBuffer());s+=' '+r.status+','+v.length+','+v[0]}catch(e){s+=' FAILED'}}
const f=new Uint8Array(await (await fetch('data.bin')).arrayBuffer());b.textContent=s+' ALL '+f.length})()</script>""".encode())
    write("תמונות\\קוד.js".encode("cp862"),b"a.textContent='HEBREW-ZIP'")
    write(b"data.bin",bytes(i//10 for i in range(1000)))
archive=push("feature.zip",buffer.getvalue())
steps=[]
def done(name): steps.append(name); print("OK",name,flush=True)

def part_open():
    view(one,"text/html"); find("ONE CHART-4.4.9 NOJQ"); done("address without a version uses the bundled library")
    find("קבצים חסרים (1)"); done("missing local file is reported")
    tap("ספריות חסרות (2)"); tap("jquery-3.6.0"); find("גרסה קרובה"); tap("שימוש בגרסה 3.7.1")
    find("ONE CHART-4.4.9 JQ-3.7.1"); done("near version after approval")
def part_archive():
    view(archive,"application/zip"); find("HEBREW-ZIP"); done("Hebrew names and backslashes in ZIP")
    find("RANGE 206,100,0 206,100,60 206,50,95 206,100,90 ALL 1000"); done("byte ranges")
    count=len(re.findall(r"\* Hist .*"+re.escape(pkg)+r"/\.MainActivity",adb("shell","dumpsys","activity","activities")))
    assert count==1,count
    done("files open as tabs of one window")
def part_screen():
    # Android explains full screen once, over the application.
    adb("shell","settings","put","secure","immersive_mode_confirmations","confirmed")
    view(one,"text/html"); find("ONE CHART")
    size=list(map(int,re.findall(r"\d+",adb("shell","wm","size").splitlines()[-1])))
    tap("תפריט"); tap("מסך מלא"); time.sleep(3)
    web=next(n for n in nodes() if n.get("class")=="android.webkit.WebView")
    bounds=list(map(int,re.findall(r"\d+",web.get("bounds"))))
    assert bounds==[0,0,*size],(bounds,size)
    adb("shell","input","keyevent","4"); find("כרטיסייה חדשה"); done("full screen and back")
    field=next(n for n in nodes() if n.get("class")=="android.widget.EditText")
    x,y,r,b=map(int,re.findall(r"\d+",field.get("bounds")))
    adb("shell","input","tap",str((x+r)//2),str((y+b)//2)); time.sleep(1); adb("shell","input","text","draft77"); find("draft77")
    adb("shell","cmd","uimode","night","yes"); time.sleep(2)
    try: find("draft77")
    finally: adb("shell","cmd","uimode","night","no")
    time.sleep(1); find("draft77"); done("dark mode keeps the page")
    adb("shell","input","keyevent","111")
def part_update():
    view(one,"text/html"); find("SAVED-BY-ONE")
    tap("תפריט"); tap("עדכון מקובץ חדש"); tap("קובץ HTML או ZIP"); tap("FeatureTwo.html")
    find("TWO CHART"); find("SAVED-BY-ONE"); done("update keeps the stored data")
parts={"open":part_open,"archive":part_archive,"screen":part_screen,"update":part_update}
for name in sys.argv[1:] or parts: parts[name]()
print("PASS",len(steps))
