"""Adds homebrew games to the store list (data/store.json) from the open homebrew databases on GitHub.

    python tools/add_homebrew.py gb tobutobugirldeluxe 1.png "What it is, in a sentence."

The first word picks the database: gb, gba or nes. Only games with a license that allows sharing are taken. Each file is
pinned to the revision it was added from, with its size and Git checksum, so what a player downloads can't change later.
"""
import functools, json, pathlib, re, sys, urllib.parse, urllib.request
ROOT = pathlib.Path(__file__).resolve().parent.parent; LIST = ROOT / "data/store.json"
FROM = {"gb": "gbdev/database", "gba": "gbadev-org/games", "nes": "nesdev-org/homebrew-db"}
SYSTEMS = {".gb": "nintendo_gameboy", ".gbc": "nintendo_gameboycolor", ".gba": "nintendo_gameboyadvance", ".nes": "nintendo_nes"}

def get(url): return json.loads(urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "Universal-catalog-check"}), timeout=40).read().decode("utf-8", "replace"), strict=False)
@functools.cache
def index(repo):
    at = get(f"https://api.github.com/repos/{repo}/commits/master")["sha"]
    return at, {x["path"]: x for x in get(f"https://api.github.com/repos/{repo}/git/trees/{at}?recursive=1")["tree"]}
def people(d): return d if isinstance(d, str) else ", ".join(x if isinstance(x, str) else x["name"] for x in d[:2])

def make(db, slug, picture, about, name=None, players=1, featured=False):
    repo = FROM[db]; at, files = index(repo); raw = lambda f: f"https://raw.githubusercontent.com/{repo}/{at}/" + urllib.parse.quote(f"entries/{slug}/{f}")
    d = get(raw("game.json")); license = d.get("license") or d.get("gameLicense")
    if not license: raise SystemExit(f"{slug} has no license, so it can't be shared.")
    roms = [f for f in d["files"] if f.get("playable")]; rom = next((f for f in roms if f.get("default")), roms[0])["filename"]; blob = files[f"entries/{slug}/{rom}"]
    if f"entries/{slug}/{picture}" not in files: raise SystemExit(f"{slug} has no picture called {picture}.")
    system = SYSTEMS[pathlib.Path(rom).suffix.lower()]; page = d.get("repository") or d.get("gameWebsite") or f"https://github.com/{repo}/tree/{at}/entries/{slug}"
    item = {"id": "hb-" + re.sub(r"[^a-z0-9]+", "-", slug.lower()), "repo": "", "name": name or d["title"], "kind": "homebrew", "about": about, "systems": [system], "url": raw(rom), "size": blob["size"], "blob": blob["sha"], "by": people(d["developer"]), "license": license, "page": page, "shot": raw(picture)}
    item["repo"] = "homebrew:" + item["id"][3:]
    if players > 1: item["players"] = players
    if featured: item["featured"] = True
    return item

def save(items):
    l = json.loads(LIST.read_text("utf-8")); new = {i["id"] for i in items}
    l["items"] = [i for i in l["items"] if i["id"] not in new] + items; l["version"] += 1
    LIST.write_text('{"format": %d, "version": %d, "items": [\n' % (l["format"], l["version"]) + ",\n".join(" " + json.dumps(i, ensure_ascii=False, separators=(",", ":")) for i in l["items"]) + "\n]}\n", "utf-8", newline="\n")

if __name__ == "__main__":
    if len(sys.argv) != 5: raise SystemExit(__doc__)
    save([make(*sys.argv[1:])]); print("Added. Check it with: python tools/check_catalog.py")
