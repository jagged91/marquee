"""Checks every store entry against GitHub: the repo exists, isn't archived away, and a Windows asset matches."""
import json, os, pathlib, re, sys, urllib.request, urllib.error
ROOT = pathlib.Path(__file__).resolve().parent.parent
HDR = {"User-Agent": "Universal-catalog-check", "Accept": "application/vnd.github+json"}
if os.environ.get("GITHUB_TOKEN"): HDR["Authorization"] = "Bearer " + os.environ["GITHUB_TOKEN"]
def get(url): return json.load(urllib.request.urlopen(urllib.request.Request(url, headers=HDR), timeout=30))
def head(url):
    try: return urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "Universal", "Range": "bytes=0-0"}), timeout=30).status in (200, 206)
    except urllib.error.HTTPError: return False
NEVER = re.compile(r"arm64|aarch64|\bdbg\b|-dbg-|debug|\.pdb|symbols|source", re.I)  # keep in step with StoreService.Never
bad = 0
for e in json.loads((ROOT / "data/catalog.json").read_text("utf-8")):
    if len(sys.argv) > 1 and e["id"] not in sys.argv[1:]: continue
    try:
        rs = get(f"https://api.github.com/repos/{e['repo']}/releases?per_page=5")
        rs = [r for r in rs if not r["draft"]]
        r = next((r for r in rs if not r["prerelease"]), None) or rs[0]
        if e.get("prerelease"): r = rs[0]
        v = r["tag_name"].lstrip("v")
        if "url" in e:
            ok = all(head(u.replace("{version}", v)) for u in [e["url"], *e.get("extra", [])]); hit = v
        else:
            m = [a["name"] for a in r["assets"] if re.search(e["asset"], a["name"], re.I) and not NEVER.search(a["name"])]
            ok, hit = bool(m), m[:2]
        for u in [e.get("icon"), e.get("shot")]:
            if u and not (head(u) if "/" in u else (ROOT / "data" / u).exists()): ok = False; print("     picture missing:", u)
        print("ok  " if ok else "MISS", e["id"], r["tag_name"], hit if ok else [a["name"] for a in r["assets"]][:14])
        bad += not ok
    except Exception as x: bad += 1; print("FAIL", e["id"], e["repo"], x)
sys.exit(bad > 0)
