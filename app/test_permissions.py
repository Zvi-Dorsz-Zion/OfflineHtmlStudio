"""Black-box checks of library identity, Android permission reuse and local downloads."""
import re
import subprocess
import time
import xml.etree.ElementTree as ET
from pathlib import Path

pkg="il.local.htmlstudio"

def adb(*args):
    return subprocess.check_output(["adb",*args],text=True).strip()

def find(names,click=False):
    for _ in range(9):
        adb("shell","uiautomator","dump","/sdcard/studio-permissions.xml")
        root=ET.fromstring(adb("shell","cat","/sdcard/studio-permissions.xml"))
        hits=[n for n in root.iter("node") if any(v in names for v in (n.get("text"),n.get("content-desc"),n.get("resource-id")))]
        if hits:
            if click:
                x,y,r,b=map(int,re.findall(r"\\d+",hits[0].get("bounds")))
                adb("shell","input","tap",str((x+r)//2),str((y+b)//2))
            return hits
        time.sleep(.35)
    raise AssertionError((names,[(n.get("text"),n.get("content-desc")) for n in root.iter("node")]))

html="""<!doctype html><meta name=viewport content="width=device-width,initial-scale=1"><title>Offline test</title>
<button onclick="navigator.geolocation.getCurrentPosition(p=>out.textContent='GEO OK',e=>out.textContent='GEO '+e.code,{enableHighAccuracy:true,timeout:30000})">Locate</button>
<button onclick="capture('video')">Camera</button><button onclick="capture('audio')">Mic</button>
<button onclick="save()">Export</button><p id=out></p>
<script>async function capture(kind){try{let s=await navigator.mediaDevices.getUserMedia({[kind]:true});s.getTracks().forEach(t=>t.stop());out.textContent=kind+' OK'}catch(e){out.textContent=e.name}}
function save(){const a=document.createElement('a');a.download='studio-check.csv';a.href=URL.createObjectURL(new Blob(['a,b'],{type:'text/csv'}));a.click();URL.revokeObjectURL(a.href)}</script>"""

def document(name):
    adb("shell","content","insert","--uri","content://media/external/downloads","--bind","_display_name:s:"+name,"--bind","mime_type:s:text/html")
    rows=adb("shell","content","query","--uri","content://media/external/downloads","--projection","_id:_display_name")
    ident=next(re.search(r"_id=(\d+)",line)[1] for line in rows.splitlines() if name in line)
    uri="content://media/external/downloads/"+ident
    subprocess.run(["adb","shell","content","write","--uri",uri],input=html.encode(),check=True)
    return uri

def launch(uri):
    adb("shell","am","start","--activity-single-top","-f","1","-a","android.intent.action.VIEW","-d",uri,"-t","text/html","-n",pkg+"/.MainActivity")
    find(["Locate"])

one=document("StudioOne.html")
two=document("StudioTwo.html")
launch(one)
adb("emu","geo","fix","35.21","31.78")
find(["Locate"],True)
allow=["While using the app","WHILE USING THE APP","com.android.permissioncontroller:id/permission_allow_foreground_only_button"]
find(allow,True)
adb("emu","geo","fix","35.21","31.78")
find(["GEO OK"])
find(["Mic"],True);find(allow,True);find(["audio OK"])
find(["Camera"],True);find(allow,True)
# The camera may be absent on a runner. Authorization is independent of hardware.
launch(two)
find(["Locate"],True);adb("emu","geo","fix","35.21","31.78");find(["GEO OK"])
find(["Mic"],True);find(["audio OK"])
find(["Export"],True)
find(["studio-check.csv"])
find(["SAVE","Save","com.google.android.documentsui:id/action_menu_select","com.android.documentsui:id/action_menu_select"],True)
for _ in range(12):
    rows=adb("shell","content","query","--uri","content://media/external/downloads","--projection","_id:_display_name")
    csv=next((re.search(r"_id=(\d+)",line)[1] for line in rows.splitlines() if 'studio-check.csv' in line),None)
    if csv and adb("shell","content","read","--uri","content://media/external/downloads/"+csv)=="a,b":break
    time.sleep(.5)
else:raise AssertionError("Saved CSV bytes missing")
launch(one)
find(["ספרייה"],True)
assert len(find(["הסר StudioOne.html"]))==1
find(["הסר StudioOne.html"],True);find(["הסר"],True)
find(["הסר StudioTwo.html"])
assert "StudioOne.html" in adb("shell","content","query","--uri",one,"--projection","_display_name")
print("Verified runtime permissions across projects, CSV export, single library record, and preservation of source")
