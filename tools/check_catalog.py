"""Checks every store entry against GitHub: the repo exists, isn't archived away, and a Windows asset matches."""
import concurrent.futures, json, os, pathlib, re, sys, urllib.request, urllib.error
ROOT = pathlib.Path(__file__).resolve().parent.parent
HDR = {"User-Agent": "Universal-catalog-check", "Accept": "application/vnd.github+json"}
if os.environ.get("GITHUB_TOKEN"): HDR["Authorization"] = "Bearer " + os.environ["GITHUB_TOKEN"]
def get(url): return json.load(urllib.request.urlopen(urllib.request.Request(url, headers=HDR), timeout=30))
def head(url):
    try: return urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "Universal", "Range": "bytes=0-0"}), timeout=30).status in (200, 206)
    except urllib.error.HTTPError: return False
NEVER = re.compile(r"arm64|aarch64|\bdbg\b|-dbg-|debug|\.pdb|symbols|source", re.I)  # keep in step with StoreService.Never
def size(url):
    with urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "Universal", "Range": "bytes=0-0"}), timeout=30) as r: return int((r.headers.get("Content-Range") or "/-1").rsplit("/", 1)[1])
def check(e):
    lost = []
    if e["kind"] == "homebrew": n = size(e["url"]); ok, hit = n == e["size"], f"{n} bytes"; tag = "pinned"
    else:
        rs = [r for r in get(f"https://api.github.com/repos/{e['repo']}/releases?per_page=8") if not r["draft"]]
        r = next((r for r in rs if not r["prerelease"]), None) or rs[0]
        if e.get("prerelease"): r = rs[0]
        tag = r["tag_name"]; v = tag.lstrip("v")
        if "url" in e: ok = all(head(u.replace("{version}", v)) for u in [e["url"], *e.get("extra", [])]); hit = v
        else: m = [a["name"] for a in r["assets"] if re.search(e["asset"], a["name"], re.I) and not NEVER.search(a["name"])]; ok, hit = bool(m), m[:2] or [a["name"] for a in r["assets"]][:14]
    for u in [e.get("icon"), e.get("shot")]:
        if u and not (head(u) if "/" in u else (ROOT / "data" / u).exists()): ok = False; lost.append(u)
    return ok, tag, hit, lost
def safe(e):
    try: return e, *check(e)
    except Exception as x: return e, False, "failed", repr(x), []
items = json.loads((ROOT / "data/catalog.json").read_text("utf-8")) + json.loads((ROOT / "data/store.json").read_text("utf-8"))["items"]
if len(sys.argv) > 1: items = [e for e in items if e["id"] in sys.argv[1:]]
bad = 0
with concurrent.futures.ThreadPoolExecutor(6) as pool:
    for e, ok, tag, hit, lost in pool.map(safe, items):
        bad += not ok; print("ok  " if ok else "MISS", e["id"], tag, hit)
        for u in lost: print("     picture missing:", u)
sys.exit(bad > 0)
