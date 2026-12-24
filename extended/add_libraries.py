"""Add pinned libraries to resources.zip. Every download is checked against its published digest.

Run from the project folder: python -B extended/add_libraries.py
Existing entries stay as they are, so the script can be extended and run again.
"""
import base64
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
from pathlib import Path
import re
import time
from urllib.error import HTTPError, URLError
from urllib.request import Request, urlopen
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo

HERE = Path(__file__).resolve().parent
BASE = HERE.parent / "app/src/main/assets/offline/catalog.tsv"
TEXT, UI, DATA, DRAW, FONTS = ("טקסט, מסמכים ומולטימדיה", "ממשק ועיצוב", "נתונים, זמן וחישוב",
                              "תרשימים, ציור ואנימציה", "גופנים עבריים")
GITHUB = "https://raw.githubusercontent.com/"

# category, npm package, versions, files, cdnjs name, how a package path is written on cdnjs
strip = lambda prefix: lambda path: path[len(prefix):] if path.startswith(prefix) else path
BOOTSTRAP = ["dist/css/bootstrap.min.css", "dist/css/bootstrap.rtl.min.css", "dist/js/bootstrap.min.js", "dist/js/bootstrap.bundle.min.js"]
AWESOME = ["css/all.min.css", "webfonts/fa-solid-900.woff2", "webfonts/fa-regular-400.woff2", "webfonts/fa-brands-400.woff2"]
SELECT2 = ["dist/js/select2.min.js", "dist/css/select2.min.css", "dist/js/i18n/he.js"]
PACKAGES = [
    (UI, "bootstrap", ["4.6.2"], [BOOTSTRAP[0], *BOOTSTRAP[2:]], "bootstrap", strip("dist/")),
    (UI, "bootstrap", ["5.1.3", "5.2.3", "5.3.0", "5.3.2", "5.3.3", "5.3.9"], BOOTSTRAP, "bootstrap", strip("dist/")),
    (UI, "jquery", ["1.12.4", "2.2.4", "3.5.1", "3.6.0", "3.6.4", "3.7.0"], ["dist/jquery.min.js"], "jquery", strip("dist/")),
    (UI, "jquery", ["3.5.1"], ["dist/jquery.slim.min.js"], "jquery", strip("dist/")),
    (DRAW, "chart.js", ["2.9.4"], ["dist/Chart.min.js", "dist/Chart.bundle.min.js"], "Chart.js", strip("dist/")),
    (DRAW, "chart.js", ["3.9.1"], ["dist/chart.min.js"], "Chart.js", strip("dist/")),
    (DRAW, "chart.js", ["4.4.0", "4.4.1"], ["dist/chart.umd.js"], "Chart.js", strip("dist/")),
    (TEXT, "jspdf", ["2.5.1"], ["dist/jspdf.umd.min.js"], "jspdf", strip("dist/")),
    (UI, "react", ["17.0.2", "18.2.0", "18.3.1"], ["umd/react.production.min.js", "umd/react.development.js"], "react", strip("")),
    (UI, "react-dom", ["17.0.2", "18.2.0", "18.3.1"], ["umd/react-dom.production.min.js", "umd/react-dom.development.js"], "react-dom", strip("")),
    (UI, "@babel/standalone", ["7.29.21"], ["babel.min.js"], "babel-standalone", strip("")),
    (UI, "sortablejs", ["1.15.0", "1.15.2"], ["Sortable.min.js"], "Sortable", strip("")),
    (UI, "@fortawesome/fontawesome-free", ["5.15.4"], AWESOME, "font-awesome", strip("")),
    (UI, "@fortawesome/fontawesome-free", ["6.0.0", "6.4.0", "6.5.1", "6.7.2"], [*AWESOME, "webfonts/fa-v4compatibility.woff2"], "font-awesome", strip("")),
    (UI, "bootstrap-icons", ["1.11.3", "1.13.2"], ["font/bootstrap-icons.min.css", "font/bootstrap-icons.css", "font/fonts/bootstrap-icons.woff2"], "bootstrap-icons", strip("")),
    (UI, "lucide", ["1.96.0"], ["dist/umd/lucide.min.js"], None, None),
    (UI, "@tailwindcss/browser", ["4.3.5"], ["dist/index.global.js"], None, None),
    (UI, "tailwindcss", ["2.2.19"], ["dist/tailwind.min.css"], "tailwindcss", strip("dist/")),
    (UI, "alpinejs", ["3.13.3", "3.17.6"], ["dist/cdn.min.js"], "alpinejs", strip("dist/")),
    (UI, "select2", ["4.0.13", "4.1.0-rc.0"], SELECT2, "select2", strip("dist/")),
    (UI, "select2", ["4.0.13"], ["dist/js/select2.full.min.js"], "select2", strip("dist/")),
    (UI, "jquery-ui-dist", ["1.13.2"], ["jquery-ui.min.js", "jquery-ui.min.css"] + ["images/ui-icons_%s_256x240.png" % c for c in
        ("444444", "555555", "777620", "777777", "cc0000", "ffffff")], None, None),
    (DATA, "datatables.net", ["1.13.6"], ["js/jquery.dataTables.min.js"], None, None),
    (DATA, "datatables.net", ["2.1.8"], ["js/dataTables.min.js"], None, None),
    (DATA, "datatables.net-dt", ["1.13.6"], ["css/jquery.dataTables.min.css"], None, None),
    (DATA, "datatables.net-dt", ["2.1.8"], ["css/dataTables.dataTables.min.css"], None, None),
    (DATA, "datatables.net-bs5", ["1.13.6", "2.1.8"], ["js/dataTables.bootstrap5.min.js", "css/dataTables.bootstrap5.min.css"], None, None),
    (DATA, "dompurify", ["3.0.6", "3.5.2"], ["dist/purify.min.js"], "dompurify", strip("dist/")),
    (TEXT, "xlsx", ["0.18.5"], ["dist/xlsx.full.min.js"], "xlsx", strip("dist/")),
    (TEXT, "pdfjs-dist", ["3.11.174"], ["build/pdf.min.js", "build/pdf.worker.min.js"], "pdf.js", strip("build/")),
    (TEXT, "pdf-lib", ["1.17.1"], ["dist/pdf-lib.min.js"], "pdf-lib", strip("dist/")),
    (TEXT, "mammoth", ["1.6.0", "1.13.1"], ["mammoth.browser.min.js"], "mammoth", strip("")),
    (TEXT, "html2pdf.js", ["0.10.1"], ["dist/html2pdf.bundle.min.js"], "html2pdf.js", strip("dist/")),
    (TEXT, "qrcodejs", ["1.0.0"], ["qrcode.min.js"], "qrcodejs", strip("")),
    (TEXT, "jsbarcode", ["3.11.5", "3.12.3"], ["dist/JsBarcode.all.min.js"], "jsbarcode", strip("dist/")),
    (DRAW, "three", ["0.128.0"], ["examples/js/controls/OrbitControls.js"], None, None),
]
LICENSES = {
    "alpinejs": GITHUB + "alpinejs/alpine/main/LICENSE.md",
    "jsbarcode": GITHUB + "lindell/JsBarcode/master/MIT-LICENSE.txt",
}
LICENSE_NAMES = {"qrcodejs": "MIT"}
# Addresses outside npm and cdnjs. The CDN publishes no digest for these, so they are pinned here.
UI_ICONS = ["images/ui-icons_%s_256x240.png" % c for c in ("444444", "555555", "777620", "777777", "cc0000", "ffffff")]
EXTRA = (["https://cdn.tailwindcss.com/3.4.17",
          "https://code.jquery.com/ui/1.13.2/jquery-ui.min.js", "https://code.jquery.com/ui/1.13.2/jquery-ui.js",
          "https://code.jquery.com/ui/1.13.2/themes/base/jquery-ui.css",
          "https://cdnjs.cloudflare.com/ajax/libs/jqueryui/1.13.2/jquery-ui.min.js",
          "https://cdnjs.cloudflare.com/ajax/libs/jqueryui/1.13.2/themes/base/jquery-ui.min.css",
          "https://cdn.datatables.net/1.13.6/js/jquery.dataTables.min.js", "https://cdn.datatables.net/1.13.6/css/jquery.dataTables.min.css",
          "https://cdn.datatables.net/1.13.6/js/dataTables.bootstrap5.min.js", "https://cdn.datatables.net/1.13.6/css/dataTables.bootstrap5.min.css",
          "https://cdn.datatables.net/2.1.8/js/dataTables.min.js", "https://cdn.datatables.net/2.1.8/css/dataTables.dataTables.min.css",
          "https://cdn.datatables.net/2.1.8/js/dataTables.bootstrap5.min.js", "https://cdn.datatables.net/2.1.8/css/dataTables.bootstrap5.min.css",
          "https://cdn.datatables.net/plug-ins/1.13.6/i18n/he.json", "https://cdn.datatables.net/plug-ins/2.1.8/i18n/he.json",
          "https://cdnjs.cloudflare.com/ajax/libs/datatables/1.10.21/js/jquery.dataTables.min.js",
          "https://cdnjs.cloudflare.com/ajax/libs/datatables/1.10.21/css/jquery.dataTables.min.css",
          "https://cdn.jsdelivr.net/gh/davidshimjs/qrcodejs/qrcode.min.js"]
         + ["https://code.jquery.com/ui/1.13.2/themes/base/" + name for name in UI_ICONS]
         + ["https://cdnjs.cloudflare.com/ajax/libs/jqueryui/1.13.2/themes/base/" + name for name in UI_ICONS])
# Google Fonts family, npm package, version, style files
FAMILIES = [
    ("Heebo", "@fontsource-variable/heebo", "5.3.1", ["index.css"]),
    ("Rubik", "@fontsource-variable/rubik", "5.3.1", ["index.css"]),
    ("Assistant", "@fontsource-variable/assistant", "5.3.1", ["index.css"]),
    ("Frank Ruhl Libre", "@fontsource-variable/frank-ruhl-libre", "5.3.1", ["index.css"]),
    ("Noto Sans Hebrew", "@fontsource-variable/noto-sans-hebrew", "5.3.1", ["index.css"]),
    ("Noto Serif Hebrew", "@fontsource-variable/noto-serif-hebrew", "5.3.1", ["index.css"]),
    ("David Libre", "@fontsource/david-libre", "5.3.1", ["400.css", "500.css", "700.css"]),
]

def get(url):
    for attempt in range(4):
        try:
            with urlopen(Request(url, headers={"User-Agent": "Mozilla/5.0 (library catalog builder)"}), timeout=60) as r:
                return r.read()
        except HTTPError as e:
            if e.code in (403, 404):
                raise SystemExit("Missing: " + url)
            time.sleep(1 + attempt)
        except (URLError, TimeoutError):
            time.sleep(1 + attempt)
    raise SystemExit("Download failed: " + url)

def listing(package, version):
    return json.loads(get("https://data.jsdelivr.com/v1/packages/npm/%s@%s?structure=flat" % (package, version)))

def npm_file(package, version, path, info):
    data = get("https://cdn.jsdelivr.net/npm/%s@%s/%s" % (package, version, path))
    expected = next((f["hash"] for f in info["files"] if f["name"] == "/" + path), None)
    if expected is None or base64.b64encode(hashlib.sha256(data).digest()).decode() != expected:
        raise SystemExit("Digest mismatch: %s@%s/%s" % (package, version, path))
    return data

with ZipFile(HERE / "resources.zip") as archive:
    stored = {name: archive.read(name) for name in archive.namelist()}
catalog = dict(line.split("\t") for line in stored.pop("catalog.tsv").decode().splitlines())
base = {line.split("\t")[0] for line in BASE.read_text(encoding="utf-8").splitlines()}
libraries = json.loads((HERE / "libraries.json").read_text(encoding="utf-8"))
index = {(e["package"], e["version"]): e for e in libraries}

def store(data, suffix):
    name = hashlib.sha256(data).hexdigest()[:24] + "." + suffix
    stored[name] = data
    return name
def add(url, name):
    if url in base:
        return
    if catalog.get(url, name) != name:
        raise SystemExit("Conflicting content for " + url)
    catalog[url] = name
def notice(item):
    package, version = item
    info = infos[item]
    licenses = [f["name"][1:] for f in info["files"] if re.fullmatch(r"/licen[sc]e(-mpl)?(\.\w+)?", f["name"], re.I)]
    text = b"\n\n".join(npm_file(package, version, name, info) for name in licenses) or get(LICENSES[package])
    meta = json.loads(get("https://registry.npmjs.org/%s/%s" % (package, version)))
    return meta.get("license") or LICENSE_NAMES[package], text
def entry(category, package, version):
    if (package, version) not in index:
        license, text = notices[package, version]
        index[package, version] = {"category": category, "package": package, "version": version,
                                   "license": license, "notices": store(text, "txt"), "files": []}
        libraries.append(index[package, version])
    return index[package, version]

pool = ThreadPoolExecutor(12)
versions = sorted({(p, v) for _, p, vs, *_ in PACKAGES for v in vs} | {(p, v) for _, p, v, _ in FAMILIES} | set(index))
infos = dict(zip(versions, pool.map(lambda pv: listing(*pv), versions)))
fresh = [pv for pv in versions if pv not in index]
notices = dict(zip(fresh, pool.map(notice, fresh)))
cdnjs = sorted({(name, v) for _, _, vs, _, name, _ in PACKAGES if name for v in vs})
def integrity(item):
    try:
        with urlopen(Request("https://api.cdnjs.com/libraries/%s/%s?fields=sri" % item, headers={"User-Agent": "Mozilla/5.0"}), timeout=60) as r:
            return json.load(r).get("sri", {})
    except HTTPError:
        return {}
sri = dict(zip(cdnjs, pool.map(integrity, cdnjs)))

jobs = [(c, p, v, f, name, write) for c, p, vs, files, name, write in PACKAGES for v in vs for f in files]
contents = list(pool.map(lambda j: npm_file(j[1], j[2], j[3], infos[j[1], j[2]]), jobs))
skipped = []
for (category, package, version, path, name, write), data in zip(jobs, contents):
    record = entry(category, package, version)
    if path not in record["files"]:
        record["files"].append(path)
    file = store(data, path.rsplit(".", 1)[1])
    for host in ("https://cdn.jsdelivr.net/npm/", "https://unpkg.com/"):
        add("%s%s@%s/%s" % (host, package, version, path), file)
    if not name:
        continue
    # cdnjs may minify a file by itself, so it gets its own copy whenever the bytes differ.
    target = write(path)
    options = [target] if ".min." in target or target.endswith("woff2") else [target, re.sub(r"(\.\w+)$", r".min\1", target)]
    for option in options:
        digest = sri[name, version].get(option)
        url = "https://cdnjs.cloudflare.com/ajax/libs/%s/%s/%s" % (name, version, option)
        if not digest and option.endswith("woff2"):
            # cdnjs publishes no digest for fonts. Accept its address only for the verified npm bytes.
            if get(url) == data:
                add(url, file)
                continue
        if not digest:
            skipped.append("cdnjs %s %s %s" % (name, version, option))
            continue
        kind, expected = digest.split("-", 1)
        remote = data
        if base64.b64encode(hashlib.new(kind, data).digest()).decode() != expected:
            remote = get(url)
            if base64.b64encode(hashlib.new(kind, remote).digest()).decode() != expected:
                raise SystemExit("Digest mismatch: " + url)
        add(url, store(remote, option.rsplit(".", 1)[1]))

for url, data in zip(EXTRA, pool.map(get, EXTRA)):
    suffix = url.rsplit(".", 1)[1]
    add(url, store(data, suffix if suffix in ("css", "json", "png") else "js"))

for family, package, version, styles in FAMILIES:
    info = infos[package, version]
    record = entry(FONTS, package, version)
    css = []
    for style in styles:
        for block in re.findall(r"@font-face\s*{.*?}", npm_file(package, version, style, info).decode(), re.S):
            path = re.search(r"url\(\.?/?(files/[^)]+\.woff2)\)", block)[1]
            if not re.search(r"-(hebrew|latin|latin-ext)-(wght|\d+)-normal", path):
                continue
            file = store(npm_file(package, version, path, info), "woff2")
            if path not in record["files"]:
                record["files"].append(path)
            address = "https://fonts.gstatic.com/offline/" + path[6:]
            add(address, file)
            weight = re.search(r"font-weight:\s*([^;]+);", block)[1]
            coverage = re.search(r"unicode-range:\s*([^;}]+)", block)[1].strip()
            css.append("@font-face{font-family:'%s';font-style:normal;font-display:swap;font-weight:%s;src:url(%s) format('woff2');unicode-range:%s}\n"
                       % (family, weight, address, coverage))
    add("https://fonts.googleapis.com/css2?family=" + family.replace(" ", "+"), store("".join(css).encode(), "css"))

# An address without a path means the package's default file.
for (package, version), record in index.items():
    default = (infos[package, version].get("default") or "").lstrip("/")
    for path in (default, default.replace(".min.", ".")):
        if path in record["files"]:
            add("https://cdn.jsdelivr.net/npm/%s@%s" % (package, version), catalog["https://cdn.jsdelivr.net/npm/%s@%s/%s" % (package, version, path)])
            break

used = set(catalog.values()) | {e["notices"] for e in libraries}
order = {c: i for i, c in enumerate((TEXT, UI, DATA, DRAW, FONTS))}
libraries.sort(key=lambda e: (order[e["category"]], e["package"], [int(n) if n.isdigit() else -1 for n in re.split(r"[.-]", e["version"])]))
with ZipFile(HERE / "resources.zip", "w", ZIP_DEFLATED, compresslevel=9) as archive:
    stored["catalog.tsv"] = "".join("%s\t%s\n" % row for row in sorted(catalog.items())).encode()
    for name in sorted(stored):
        if name in used or name == "catalog.tsv":
            item = ZipInfo(name, (2026, 12, 24, 0, 0, 0))
            item.compress_type = ZIP_DEFLATED
            archive.writestr(item, stored[name])
(HERE / "libraries.json").write_text(json.dumps(libraries, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

names = {e["package"] for e in libraries} - {"jquery", "chart.js", "three"}
lines = ["# הספריות במהדורה המורחבת", "",
         "המהדורה כוללת את ארבע ספריות הבסיס ועוד %d חבילות לדפי HTML מקומיים, חלקן בכמה גרסאות. הקישור בכל שורה מפנה לקובץ הראשון של אותה חבילה. קבצים נוספים מפורטים ברשימה המלאה." % len(names), "",
         "[קובצי החבילות והרישיונות](libraries.json)", "",
         "ספריות הבסיס הן Three.js r128, ‏jQuery 3.7.1, ‏Leaflet 1.9.4 ו־Chart.js 4.4.9.", "",
         "## איך נבחר הקובץ", "",
         "- כתובת מדויקת מקבלת את אותו קובץ בדיוק. כתובת בלי גרסה, או עם גרסה חלקית כמו `@5` או `@latest`, מקבלת את הגרסה המתאימה הגבוהה ביותר שכלולה.",
         "- אם הדף מבקש גרסה שאינה כלולה, אפשר לאשר שימוש בגרסה קרובה דרך „ספריות חסרות”. כשהדף מגדיר בדיקת `integrity`, הדפדפן יקבל רק את הגרסה המדויקת.",
         "- קישורים של Google Fonts מקבלים את הגופנים העבריים שברשימה. גופנים אחרים שבאותו קישור לא ייטענו.", ""]
for category in order:
    lines += ["## " + category, "", "| ספרייה | גרסה | קובץ הפצה |", "|---|---|---|"]
    for e in libraries:
        if e["category"] == category:
            lines.append("| {0} | {1} | [{2}](https://cdn.jsdelivr.net/npm/{0}@{1}/{2}) |".format(e["package"], e["version"], e["files"][0]))
    lines.append("")
lines += ["## נוספו מכתובות נוספות", "",
          "Tailwind CSS 3.4.17 לדפדפן, ‏jQuery UI 1.13.2, ‏DataTables 1.10.21, ‏1.13.6 ו־2.1.8 עם תרגום לעברית, בכתובות של האתרים הרשמיים. כולן ברישיון MIT.", ""]
(HERE / "README.md").write_text("\n".join(lines), encoding="utf-8")
print("packages", len(names), "entries", len(libraries), "addresses", len(catalog), "zip", (HERE / "resources.zip").stat().st_size)
print("\n".join(skipped))
