"""Renders launch-video.html to ui/public/launch.webm with an installed Edge. Needs websocket-client.
   python ui/tools/launch-video.py [folder for still frames]"""
import base64, json, os, pathlib, shutil, subprocess, sys, tempfile, time, urllib.request
from websocket import create_connection
here = pathlib.Path(__file__).resolve().parent; root = here.parent.parent
font = next(p for d in (pathlib.Path(os.environ.get("UI_MODULES", here.parent)),) for p in (d / "node_modules/@fontsource-variable/big-shoulders/files").glob("*latin-wght-normal.woff2") if "ext" not in p.name)
systems = json.load(open(root / "data/systems.json", encoding="utf-8")); systems = systems if isinstance(systems, list) else systems["systems"]
html = (here / "launch-video.html").read_text(encoding="utf-8").replace("FONT", base64.b64encode(font.read_bytes()).decode(), 1).replace("COLORS_JSON", json.dumps([s["color"] for s in systems if s.get("color")]))
tmp = pathlib.Path(tempfile.mkdtemp()); (tmp / "v.html").write_text(html, encoding="utf-8")
edge = r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"
p = subprocess.Popen([edge, "--headless=new", "--remote-debugging-port=9477", "--remote-allow-origins=*", f"--user-data-dir={tmp / 'profile'}", "--window-size=1920,1080", (tmp / "v.html").as_uri()])
try:
    for _ in range(60):
        try: page = next(x for x in json.load(urllib.request.urlopen("http://127.0.0.1:9477/json")) if x["type"] == "page" and "v.html" in x["url"]); break
        except Exception: time.sleep(.5)
    ws = create_connection(page["webSocketDebuggerUrl"], timeout=600, max_size=None); n = 0
    def js(x):
        global n; n += 1; ws.send(json.dumps({"id": n, "method": "Runtime.evaluate", "params": {"expression": x, "awaitPromise": True, "returnByValue": True}}))
        while True:
            r = json.loads(ws.recv())
            if r.get("id") == n:
                if "exceptionDetails" in r["result"]: raise SystemExit(json.dumps(r["result"]["exceptionDetails"])[:1500])
                return r["result"]["result"].get("value")
    if len(sys.argv) > 1:
        for t in (.25, .7, 1.05, 1.3, 1.55, 1.64, 1.95, 2.15, 3.0): js(f"document.fonts.load('800 100px Shoulders').then(()=>draw({t}))"); pathlib.Path(sys.argv[1], f"lv{t}.jpg").write_bytes(base64.b64decode(js("c.toDataURL('image/jpeg',.85)").split(",")[1]))
    else:
        b = base64.b64decode(js("render()")); (here.parent / "public/launch.webm").write_bytes(b); print(len(b), "bytes")
    ws.close()
finally: p.terminate(); p.wait(); time.sleep(1); shutil.rmtree(tmp, ignore_errors=True)
