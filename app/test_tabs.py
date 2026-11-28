"""Exercise the signed APK on an Android emulator through its public UI."""
import re
import subprocess
import time
import xml.etree.ElementTree as ET
from pathlib import Path

def adb(*args):
    return subprocess.check_output(["adb", *args], text=True)

def node(test):
    for _ in range(8):
        adb("shell","uiautomator","dump","/sdcard/studio-ui.xml")
        root=ET.fromstring(adb("shell","cat","/sdcard/studio-ui.xml"))
        for item in root.iter("node"):
            if test(item.attrib):
                return item.attrib
        time.sleep(.4)
    raise AssertionError([(n.get("text"),n.get("content-desc"),n.get("class")) for n in root.iter("node")])

def tap(test):
    x,y,r,b=map(int,re.findall(r"\d+",node(test)["bounds"]))
    adb("shell","input","tap",str((x+r)//2),str((y+b)//2))

def named(name):
    return lambda a: name in (a["text"],a["content-desc"])

adb("install","-r",str(next(Path("/tmp/studio-apk").glob("*.apk"))))
adb("shell","am","start","-n","il.local.htmlstudio/.MainActivity")
tap(named("פתיחת המחברת לדוגמה"))
tap(lambda a:a["class"]=="android.widget.EditText")
adb("shell","input","text","TabDraft")
adb("shell","input","keyevent","4")
tap(named("כרטיסייה חדשה"))
tap(lambda a:a["content-desc"]=="המחברת לדוגמה")
node(named("TabDraft"))
tap(named("סגירת המחברת לדוגמה"))
tap(named("תפריט כרטיסיות"))
tap(named("פתיחה מחדש של כרטיסייה שנסגרה"))
node(named("TabDraft"))
print("Live Android form survived tab switch, close and reopen")
