"""Build Windows x64 with 64-bit Python 3.9-3.12, Pillow and the .NET Framework compiler."""
import argparse
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import sys
import uuid
from zipfile import ZIP_DEFLATED, ZIP_STORED, ZipFile
import msilib as m
from msilib import schema, sequence
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parent
BUILD = ROOT / "build"
SDK = Path.home() / ".nuget/packages/microsoft.web.webview2/1.0.2792.45"
args = argparse.ArgumentParser()
args.add_argument("--build-dir", type=Path, default=BUILD)
args.add_argument("--sdk", type=Path, default=SDK)
args.add_argument("--package", action="store_true", help="also bundle the downloaded Microsoft runtimes")
args.add_argument("--extended", action="store_true")
cfg = args.parse_args()
BUILD = cfg.build_dir.resolve()
APP = BUILD / "app"
DIST = BUILD / "release"
sys.path.insert(0,str(ROOT.parent))
from edition_assets import expanded_assets, release
VERSION = release()["version"] + ".0"
# Windows Installer needs a new product code for every version, and a fixed one for each build of it.
PRODUCT = "{" + str(uuid.uuid5(uuid.NAMESPACE_URL, "OfflineHtmlStudio/%s/%s" % ("Extended" if cfg.extended else "Regular", VERSION))).upper() + "}"
os.chdir(ROOT)
for folder in (APP, DIST, BUILD / "temp"):
    folder.mkdir(parents=True, exist_ok=True)
tempfile.tempdir = str(BUILD / "temp")
csc = Path(os.environ["SystemRoot"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
sdk = cfg.sdk
icon = BUILD / "studio.ico"
im = Image.new("RGBA", (256, 256))
d = ImageDraw.Draw(im)
d.rounded_rectangle((6, 6, 250, 250), radius=50, fill="#114e49")
d.rounded_rectangle((37, 58, 219, 197), radius=12, fill="#f9f5dd")
d.rounded_rectangle((47, 89, 209, 187), radius=5, fill="#1d6b61")
for x in (52, 66):
    d.ellipse((x, 71, x+6, 77), fill="#1d6b61")
for line in [[(96,118),(75,138),(96,158)],[(160,118),(181,138),(160,158)],[(139,109),(117,167)]]:
    d.line(line, fill="#f9f5dd", width=10, joint="curve")
im.save(icon, sizes=[(i,i) for i in (16,24,32,48,64,128,256)])

sdk_lib = sdk / "lib/net462"
libs = ["Microsoft.Web.WebView2.Core", "Microsoft.Web.WebView2.WinForms"]
def compile_cs(output, sources, refs, resources=()):
    # A response file keeps the extended catalog within the Windows command-line limit.
    argfile = BUILD / "temp" / (output.stem + ".rsp")
    argfile.write_text("\n".join('"/resource:'+str(path)+',offline.'+path.name+'"' for path in resources),encoding="utf-8-sig")
    subprocess.run([str(csc), "/nologo", "/optimize+", "/platform:x64", "/target:winexe",
                    "/win32icon:"+str(icon), "/out:"+str(output)] +
                   ["/reference:"+str(ref)+".dll" for ref in refs] +
                   ["@"+str(argfile)] + (["/define:EXTENDED"] if cfg.extended else []) + sources, check=True)
assets = ROOT.parent / "app/src/main/assets"
if cfg.extended:
    assets_work = tempfile.TemporaryDirectory(dir=BUILD / "temp")
    assets = expanded_assets(Path(assets_work.name) / "assets")
stamp = BUILD / "temp/Version.cs"
stamp.write_text('[assembly: System.Reflection.AssemblyVersion("%s.0")]\n' % VERSION, encoding="utf-8")
compile_cs(APP/"OfflineHtmlStudio.exe", [str(stamp),"Program.cs","LocalProject.cs","Studio.cs","ProjectPane.cs","OfflineLibraries.cs","LibraryCatalog.cs"],
           ["System.Windows.Forms","System.Drawing","System.IO.Compression","System.IO.Compression.FileSystem",
            "System.Web.Extensions",csc.parent/"WPF/WindowsBase"]+[sdk_lib/name for name in libs],
           sorted((assets/"offline").iterdir()))
if cfg.extended:
    assets_work.cleanup()
for name in libs:
    shutil.copy2(sdk_lib/(name+".dll"),APP)
shutil.copy2(sdk/"runtimes/win-x64/native/WebView2Loader.dll",APP)
for doc in ("LICENSE.txt","NOTICE.txt"):
    shutil.copy2(sdk/doc,APP/("WebView2-"+doc))
shutil.copytree(ROOT.parent/"app/src/main/assets/demo",APP/"demo",dirs_exist_ok=True)
compile_cs(BUILD/"Setup.exe",["Setup.cs"],["System.Windows.Forms","System.Drawing"])
shutil.copy2(BUILD/"Setup.exe",APP/"InstallResult.exe")
msi = DIST/"OfflineHtmlStudio-Windows-x64.msi"
db = m.init_database(str(msi),schema,"Offline HTML Studio Extended" if cfg.extended else "Offline HTML Studio",
                     PRODUCT, VERSION,"Zvi-Dorsz-Zion")
# Per-user, compressed package. The installer never changes the user's default browser.
si = db.GetSummaryInformation(5)
si.SetProperty(m.PID_WORDCOUNT,10)
si.Persist()
m.add_data(db,"Property",[("ALLUSERS","2"),("MSIINSTALLPERUSER","1"),
           ("ARPURLINFOABOUT","https://github.com/Zvi-Dorsz-Zion/OfflineHtmlStudio")])
m.add_data(db,"LaunchCondition",[("Installed OR VersionNT64","64-bit Windows is required.")])
# Version 1.0 shipped without an UpgradeCode. Include it in the removal list
# when Windows Installer finds its per-user uninstall registration.
upgrade_code="{B911F546-BC95-474B-8B5F-B17FB56B09EF}"
legacy="{B48989DC-FC63-4F1C-9CC7-226DC0D8DD16}"
m.add_data(db,"Property",[("UpgradeCode",upgrade_code),("SecureCustomProperties","OLDERSTUDIO;LEGACYSTUDIO")])
m.add_data(db,"Upgrade",[(upgrade_code,None,VERSION,None,512,None,"OLDERSTUDIO")])
m.add_data(db,"RegLocator",[("PriorVersion",1,r"Software\Microsoft\Windows\CurrentVersion\Uninstall" + "\\" + legacy,"DisplayVersion",18)])
m.add_data(db,"AppSearch",[("LEGACYSTUDIO","PriorVersion")])
m.add_data(db,"CustomAction",[("IncludeLegacy",51,"OLDERSTUDIO",legacy)])
for name in ("InstallExecuteSequence","AdminExecuteSequence","AdvtExecuteSequence"):
    rows=getattr(sequence,name)
    if name=="InstallExecuteSequence":
        rows=[row for row in rows if row[0]!="RemoveExistingProducts"]
        rows += [("IncludeLegacy","LEGACYSTUDIO AND NOT Installed",1490),("RemoveExistingProducts",None,1510)]
    m.add_data(db,name,rows)
# Provide only standard UI actions, without references to custom dialogs.
m.add_data(db,"InstallUISequence",[(a,c,n) for a,c,n in sequence.InstallUISequence if n>0])
cab = m.CAB("Payload")
feature = m.Feature(db,"Studio","HTML Studio","Offline HTML Studio",0,1)
base = m.Directory(db,cab,None,str(APP),"TARGETDIR","SourceDir",0)
local = m.Directory(db,cab,base,"","LocalAppDataFolder",".",0)
programs = m.Directory(db,cab,local,"","Programs","Programs",0)
folder = m.Directory(db,cab,programs,"","INSTALLDIR","HTMLSTU~1|OfflineHtmlStudio",0)
demo = m.Directory(db,cab,folder,"demo","Demo","demo",0)
menu = m.Directory(db,cab,base,"","ProgramMenuFolder",".",0)
for dest, files in [(folder,APP.iterdir()),(demo,(APP/"demo").iterdir())]:
    for f in sorted(files):
        if not f.is_file() or f.name=="StudioSmoke.exe": continue
        ident = m.make_id("C_"+f.name)
        dest.start_component(ident,feature,0,f.name)
        dest.add_file(f.name)
app_component = m.make_id("C_OfflineHtmlStudio.exe")
m.add_data(db,"Shortcut",[("AppShortcut",menu.logical,"HTMLSTU~1|Offline HTML Studio",app_component,
           "[INSTALLDIR]OfflineHtmlStudio.exe",None,"Offline HTML Studio",None,None,None,1,"INSTALLDIR")])
key = r"Software\Classes"
progid = "OfflineHtmlStudio.Document"
rows = [("DocName",1,key+"\\"+progid,None,"Offline HTML Studio",app_component),
        ("DocIcon",1,key+"\\"+progid+r"\DefaultIcon",None,"[INSTALLDIR]OfflineHtmlStudio.exe,0",app_component),
        ("DocCommand",1,key+"\\"+progid+r"\shell\open\command",None,'"[INSTALLDIR]OfflineHtmlStudio.exe" "%1"',app_component)]
for ext in ("html","htm","zip"):
    rows.append(("OpenWith"+ext,1,key+"\\."+ext+r"\OpenWithProgids",progid,"",app_component))
m.add_data(db,"Registry",rows)
m.add_data(db,"CustomAction",[("ShowInstallResult",18,"InstallResult.exe","--finished")])
m.add_data(db,"InstallUISequence",[("ShowInstallResult",'UILevel >= 4 AND NOT (REMOVE~="ALL")',1400)])
m.add_data(db,"Binary",[("InstallNotice",m.Binary(str(BUILD/"Setup.exe")))])
m.add_data(db,"CustomAction",[("CancelledNotice",2,"InstallNotice","--cancelled"),("FailureNotice",2,"InstallNotice","--failed")])
m.add_data(db,"InstallUISequence",[("CancelledNotice","UILevel >= 4",-2),("FailureNotice","UILevel >= 4",-3)])
cab.commit(db)
db.Commit()
del db

def portable(name, engine=None):
    with ZipFile(DIST/name,"w",ZIP_DEFLATED,compresslevel=3) as z:
        z.writestr("portable.ini","portable=1\n")
        for f in APP.rglob("*"):
            if f.is_file() and f.name!="StudioSmoke.exe": z.write(f,f.relative_to(APP))
        for f in engine.rglob("*") if engine else ():
            if f.is_file(): z.write(f,Path("Runtime")/f.relative_to(engine))
# The light package uses the WebView2 runtime that is already installed on the computer.
portable("OfflineHtmlStudio-Windows-x64-Portable-Light.zip")
if cfg.package:
    runtime = BUILD/"package/MicrosoftEdgeWebView2RuntimeInstallerX64.exe"
    engines = list((BUILD/"fixed").rglob("msedgewebview2.exe"))
    if len(engines)!=1 or not runtime.exists():
        raise SystemExit("Supply the official x64 Evergreen installer and expanded Fixed Version engine under build first.")
    for executable in (runtime,engines[0]):
        subprocess.run([shutil.which("pwsh") or "powershell","-NoProfile","-Command",
            "$s=Get-AuthenticodeSignature -LiteralPath '"+str(executable).replace("'","''")+
            "'; if($s.Status -ne 'Valid' -or $s.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation'){exit 1}"],check=True)
    with ZipFile(DIST/"OfflineHtmlStudio-Windows-x64-OfflineSetup.zip","w",ZIP_STORED) as z:
        for f in [msi,runtime,BUILD/"Setup.exe"]:
            z.write(f,f.name)
    portable("OfflineHtmlStudio-Windows-x64-Portable.zip",engines[0].parent)
print("Built",msi)
