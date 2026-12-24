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
    print("Checking",names,flush=True)
    for _ in range(9):
        adb("shell","uiautomator","dump","/sdcard/studio-permissions.xml")
        root=ET.fromstring(adb("shell","cat","/sdcard/studio-permissions.xml"))
        hits=[n for n in root.iter("node") if any(v in names for v in (n.get("text"),n.get("content-desc"),n.get("resource-id")))]
        if hits:
            if click:
                x,y,r,b=map(int,re.findall(r"\d+",hits[0].get("bounds")))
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
    source=Path("/tmp")/name
    source.write_text(html,encoding="utf-8")
    path="/sdcard/Download/"+name
    adb("push",str(source),path)
    adb("shell","am","broadcast","-a","android.intent.action.MEDIA_SCANNER_SCAN_FILE","-d","file://"+path)
    for _ in range(15):
        rows=adb("shell","content","query","--uri","content://media/external/file","--projection","_id:_display_name")
        for line in rows.splitlines():
            if name in line:
                return "content://media/external/file/"+re.search(r"_id=(\d+)",line)[1]
        time.sleep(.4)
    raise AssertionError("Missing media index entry for "+name)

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
find(["Mic"],True);find(allow,True);find(["audio OK","NotReadableError"])
find(["Camera"],True);find(allow,True)
# The camera may be absent on a runner. Authorization is independent of hardware.
permissions=adb("shell","dumpsys","package",pkg)
for name in ["RECORD_AUDIO","CAMERA","ACCESS_COARSE_LOCATION"]:
    assert "android.permission."+name+": granted=true" in permissions, name
launch(two)
find(["Locate"],True);adb("emu","geo","fix","35.21","31.78");find(["GEO OK"])
find(["Mic"],True);find(["audio OK","NotReadableError"])
find(["Camera"],True);find(["video OK","NotReadableError"])
find(["Export"],True)
find(["studio-check.csv"])
find(["SAVE","Save","com.google.android.documentsui:id/action_menu_select","com.android.documentsui:id/action_menu_select"],True)
for _ in range(12):
    paths=adb("shell","find","/storage/emulated/0/Download","/storage/emulated/0/Documents","-name","studio-check.csv").splitlines()
    if any(adb("shell","cat",path)=="a,b" for path in paths):break
    time.sleep(.5)
else:raise AssertionError("Saved CSV bytes missing")
launch(one)
find(["ספרייה"],True)
assert len(find(["אפשרויות StudioOne.html"]))==1
find(["אפשרויות StudioOne.html"],True);find(["הסר"],True);find(["ביטול"]);find(["הסר"],True)
find(["אפשרויות StudioTwo.html"])
assert "StudioOne.html" in adb("shell","content","query","--uri",one,"--projection","_display_name")
print("Verified runtime permissions across projects, CSV export, single library record, and preservation of source")
