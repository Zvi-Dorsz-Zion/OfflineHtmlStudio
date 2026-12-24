"""Build and verify the offline debug APK with an installed Android SDK and JDK."""
import argparse
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import xml.etree.ElementTree as ET
from zipfile import ZipFile

from edition_assets import expanded_assets, release

ROOT = Path(__file__).resolve().parent
SRC = ROOT / "app/src/main"
parser = argparse.ArgumentParser()
parser.add_argument("--sdk", type=Path, default=Path(os.getenv("ANDROID_HOME") or Path.home() / "AppData/Local/Android/Sdk"))
parser.add_argument("--keystore", type=Path, default=Path.home() / ".android/debug.keystore")
parser.add_argument("--output", type=Path, default=ROOT / "OfflineHtmlStudio.apk")
parser.add_argument("--extended", action="store_true")
args = parser.parse_args()
version = release()
bt = args.sdk / "build-tools/35.0.0"
platform = args.sdk / "platforms/android-36/android.jar"
jdk = Path(os.environ["JAVA_HOME"]) / "bin"
apk = args.output.resolve()
if apk.exists():
    parser.error("Output already exists. Choose a new output name.")
if not args.keystore.is_file():
    parser.error("An Android debug keystore is required.")
def run(*command):
    # Older Windows SDK tools need relative paths when the project path contains Hebrew.
    argv = [str(x.relative_to(ROOT)) if isinstance(x, Path) and x.is_relative_to(ROOT) else str(x) for x in command]
    subprocess.run(argv, cwd=ROOT, check=True)

with tempfile.TemporaryDirectory(prefix="build-", dir=ROOT) as tmp:
    work = Path(tmp)
    assets = SRC / "assets"
    if args.extended:
        assets = expanded_assets(work / "assets")
    manifest = ET.parse(SRC / "AndroidManifest.xml")
    ns = "{http://schemas.android.com/apk/res/android}"
    manifest.getroot().set("package", "il.local.htmlstudio")
    manifest.getroot().set(ns + "versionCode", version["androidCode"])
    manifest.getroot().set(ns + "versionName", version["version"])
    if args.extended:
        manifest.getroot().find("application").set(ns + "label", "סטודיו HTML מורחב")
    ET.register_namespace("android", ns[1:-1])
    manifest.write(work / "AndroidManifest.xml", encoding="utf-8", xml_declaration=True)
    compiled = work / "resources.zip"
    run(bt / "aapt2.exe", "compile", "--dir", SRC / "res", "-o", compiled)
    unsigned = work / "unsigned.apk"
    run(bt / "aapt2.exe", "link", "-I", platform, "--manifest", work / "AndroidManifest.xml",
        "--min-sdk-version", "26", "--target-sdk-version", "35", "-A", assets, "-o", unsigned, compiled)
    classes = work / "classes"
    classes.mkdir()
    run(jdk / "javac.exe", "-encoding", "UTF-8", "-source", "8", "-target", "8", "-bootclasspath",
        platform, "-classpath", bt / "core-lambda-stubs.jar", "-d", classes, *sorted((SRC / "java").rglob("*.java")))
    run(jdk / "jar.exe", "cf", work / "app.jar", "-C", classes, ".")
    run(jdk / "java.exe", "-cp", bt / "lib/d8.jar", "com.android.tools.r8.D8", "--min-api", "26",
        "--lib", platform, "--output", work, work / "app.jar")
    with ZipFile(unsigned, "a") as z:
        z.write(work / "classes.dex", "classes.dex")
    aligned = work / "aligned.apk"
    run(bt / "zipalign.exe", "-p", "4", unsigned, aligned)
    signed = work / "signed.apk"
    signer = bt / "lib/apksigner.jar"
    run(jdk / "java.exe", "-jar", signer, "sign", "--ks", args.keystore, "--ks-pass", "pass:android",
        "--key-pass", "pass:android", "--ks-key-alias", "androiddebugkey", "--out", signed, aligned)
    run(jdk / "java.exe", "-jar", signer, "verify", "--verbose", signed)
    run(bt / "zipalign.exe", "-c", "4", signed)
    run(bt / "aapt.exe", "dump", "badging", signed)
    with ZipFile(signed) as z:
        assert z.testzip() is None
        assert {"assets/demo/index.html","assets/demo/app.js","assets/demo/style.css","classes.dex"} <= set(z.namelist())
    shutil.copyfile(signed, apk)
print(apk)
