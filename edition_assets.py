"""Prepare the pinned offline catalog used by both release builders."""
import hashlib
import re
import shutil
from pathlib import Path
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parent

def release():
    lines = (ROOT / "version.properties").read_text(encoding="utf-8").splitlines()
    return dict(line.split("=", 1) for line in lines if "=" in line and not line.startswith("#"))

def expanded_assets(destination):
    assets = Path(destination)
    shutil.copytree(ROOT / "app/src/main/assets", assets)
    folder = assets / "offline"
    catalog = folder / "catalog.tsv"
    with ZipFile(ROOT / "extended/resources.zip") as archive:
        merged = dict(line.split("\t") for line in catalog.read_text(encoding="utf-8").splitlines())
        for filename in archive.namelist():
            if filename == "catalog.tsv":
                continue
            data = archive.read(filename)
            if not re.fullmatch(r"[0-9a-f]{24}\.(?:js|css|json|png|woff2?|ttf|txt)", filename) or not filename.startswith(hashlib.sha256(data).hexdigest()[:24]+"."):
                raise ValueError("Unexpected library file: "+filename)
            (folder / filename).write_bytes(data)
        for line in archive.read("catalog.tsv").decode().splitlines():
            url, filename = line.split("\t")
            if not url.startswith("https://") or filename not in archive.namelist() or url in merged:
                raise ValueError("Invalid or duplicate resource: "+url)
            merged[url] = filename
        catalog.write_text("".join(url+"\t"+name+"\n" for url,name in sorted(merged.items())),encoding="utf-8")
    shutil.copy2(ROOT / "extended/libraries.json", folder / "libraries.json")
    return assets
