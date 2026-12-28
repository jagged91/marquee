import "@fontsource-variable/big-shoulders/wght.css";
import "@fontsource-variable/instrument-sans/wght.css";
import { render } from "preact";
import { useEffect, useLayoutEffect, useRef, useState } from "preact/hooks";
import { call, on } from "./bridge";
import { Bulbs, Cover, Glyph, Hints, usePad, type HintSpec } from "./components";
import { focusFirst } from "./nav";
import { sfx } from "./sfx";
import { art, asleep, boot, hero, jobs, pads, ready, scan, screen, settings, setSettings, starting, status, toasts, working, gameMenu, type Entry, type Screen } from "./state";
import { Apps, focusedEntry, Games, Home, openOptions, options, GameMenu, Options, Search, System, Systems } from "./screens/library";
import { NoEmulator, Store, StoreDetail, stageText } from "./screens/store";
import { Files } from "./screens/files";
import { QuickMenu, Settings } from "./screens/settings";
import "./styles.css";

const TABS = [["home", "Home"], ["games", "Games"], ["systems", "Systems"], ["apps", "Apps"], ["store", "Store"], ["files", "Files"], ["settings", "Settings"]] as const;

function Clock() { const [t, setT] = useState(new Date()); useEffect(() => { const i = setInterval(() => setT(new Date()), 5000); return () => clearInterval(i); }, []); return <time>{t.toLocaleTimeString(undefined, { hour: "numeric", minute: "2-digit" })}</time>; }
function Bar({ go }: { go: (n: any) => void }) {
  const at = screen.value.name === "system" ? "systems" : screen.value.name, p = pads.value[0], s = status.value, j = Object.values(jobs.value).find((x) => !x.error && x.stage !== "done");
  return <nav class="bar"><Glyph b="lb" />{TABS.map(([id, t]) => <button key={id} class={at === id ? "on" : ""} tabIndex={-1} onClick={() => go(id)}>{t}</button>)}<Glyph b="rb" />
    <div class="status">{j ? <span class="busy">{j.name}: {stageText(j)}</span> : scan.value.running && <span class="busy">{scan.value.stage === "disks" ? `Searching, ${(scan.value.folders ?? 0).toLocaleString()} folders` : "Sorting what was found"}</span>}{p && p.battery >= 0 && p.wireless && <span title={p.name}><i class="fi">{"\uE7FC"}</i>{p.battery}%</span>}<i class="fi">{s.network === "wifi" ? "\uE701" : s.network === "ethernet" ? "\uE839" : "\uF384"}</i>{s.battery !== undefined && s.battery !== null && <span>{s.battery}%</span>}<Clock /></div></nav>;
}

/** Crossfades artwork behind everything. Waits a beat so flicking through a row doesn't strobe. */
function Backdrop() {
  const [layers, set] = useState<{ k: number; src?: string }[]>([]); const k = useRef(0); const e = hero.value; const on = screen.value.name === "home"; const src = on && e?.hero ? art(e.hero) : undefined; const soft = e?.kind === "rom";
  useEffect(() => { const t = setTimeout(() => { if (!src) { set((l) => [...l.slice(-1), { k: ++k.current }]); return; } const i = new Image(); i.onload = () => set((l) => [...l.slice(-1), { k: ++k.current, src }]); i.src = src; }, 220); return () => clearTimeout(t); }, [src]);
  return <div class={`backdrop ${soft ? "soft" : ""}`} aria-hidden="true">{layers.map((l) => <div key={l.k} style={l.src ? { backgroundImage: `url(${l.src})` } : undefined} />)}</div>;
}
function Starting({ e }: { e: Entry }) { return <div class="starting" data-layer><div class="card poster"><span class="art"><Cover e={e} /></span></div><h1 data-f tabIndex={-1}>{e.name}</h1><Bulbs />{working.value && <p class="lead">{working.value}</p>}</div>; }

function Welcome() {
  const go = (full: boolean) => { setSettings({ welcomeDone: true }); if (full) call("scan", { full: true }); };
  return <div class="welcome" data-layer><h1>Marquee</h1><p>Every game on this PC, in one place, from the couch.</p><div class="keys"><span><Glyph b="a" />Play</span><span><Glyph b="x" />Options</span><span><Glyph b="y" />Search</span><span><Glyph b="menu" />Volume and power</span><span><b class="homebtn" />Home, from anywhere</span></div><p class="small">When an app needs a mouse, a pointer appears. Left stick moves it, <Glyph b="a" /> clicks, <Glyph b="y" /> opens a keyboard.</p><div><button class="big" data-f data-auto onClick={() => go(true)}>Find my games</button><button class="big ghost" data-f onClick={() => go(false)}>Look around first</button></div></div>;
}

function App() {
  const [menu, setMenu] = useState(false), [search, setSearch] = useState(false); const main = useRef<HTMLElement>(null); const sc = screen.value; const key = sc.name === "system" ? "system:" + sc.id : sc.name;
  const go = (n: Screen["name"]) => { if (n === screen.value.name) return; sfx.tab(); screen.value = { name: n } as Screen; };
  const shift = (d: number) => { const at = TABS.findIndex(([id]) => id === (screen.value.name === "system" ? "systems" : screen.value.name)); go(TABS[(at + d + TABS.length) % TABS.length][0]); };
  useLayoutEffect(() => { main.current!.scrollTop = 0; hero.value = null; requestAnimationFrame(() => focusFirst()); }, [key]);
  useEffect(() => on("home", () => { setMenu(false); setSearch(false); options.value = null; if (!document.querySelector(".welcome")) { if (screen.value.name === "home") { main.current!.scrollTo({ top: 0, behavior: "smooth" }); requestAnimationFrame(() => focusFirst(undefined, "[data-auto]")); } } }), []);
  usePad((b) => {
    if (starting.value) { if (b === "b") { sfx.back(); starting.value = null; call("launch.leave"); } return true; }
    if (!settings.value.welcomeDone) return false;
    switch (b) {
      case "lb": shift(-1); return true; case "rb": shift(1); return true;
      case "menu": sfx.select(); setMenu(true); return true; case "y": sfx.select(); setSearch(true); return true;
      case "x": { const e = focusedEntry(); if (e) openOptions(e); return true; }
      case "b": if (screen.value.name === "system") { sfx.back(); screen.value = { name: "systems" }; } else if (screen.value.name !== "home") { sfx.back(); screen.value = { name: "home" }; } else { main.current!.scrollTo({ top: 0, behavior: "smooth" }); focusFirst(undefined, "[data-auto]"); } return true;
    }
    return false;
  }, []);
  const hints: HintSpec = sc.name === "files" ? [["a", "Open"], ["x", "File options"], ["b", "Up"], ["menu", "Menu"]] : sc.name === "store" || sc.name === "settings" ? [["a", "Select"], ["y", "Search"], ["b", "Home"], ["menu", "Menu"]] : sc.name === "system" || sc.name === "games" ? [["a", "Play"], ["x", "Options"], ["lt+rt", "Jump by letter"], ["y", "Search"], ["b", "Back"]] : [["a", "Open"], ["x", "Options"], ["y", "Search"], ["menu", "Menu"]];
  return <div class={`shell ${asleep.value ? "asleep" : ""}`} data-screen={sc.name}><Backdrop /><div class="stage" data-layer><Bar go={go} /><main ref={main} data-scroll="y" key="main"><div class="page" key={key}>{sc.name === "home" ? <Home /> : sc.name === "games" ? <Games /> : sc.name === "systems" ? <Systems /> : sc.name === "system" ? <System id={sc.id} /> : sc.name === "apps" ? <Apps /> : sc.name === "store" ? <Store /> : sc.name === "files" ? <Files /> : <Settings />}</div></main><Hints items={hints} /></div>
    <StoreDetail />{menu && <QuickMenu onClose={() => setMenu(false)} goSettings={() => { setMenu(false); go("settings"); }} />}{search && <Search onClose={() => setSearch(false)} />}{options.value && <Options key={options.value.id} e={options.value} />}<NoEmulator />{gameMenu.value && <GameMenu key={gameMenu.value} id={gameMenu.value} />}{!settings.value.welcomeDone && <Welcome />}{starting.value && <Starting e={starting.value} />}
    <div class="toasts" aria-live="polite">{toasts.value.map((t) => <div key={t.id} class={t.bad ? "bad" : ""}>{t.text}</div>)}</div></div>;
}
function Root() { return ready.value ? <App /> : <div class="splash"><h1>Marquee</h1><Bulbs /></div>; }
render(<Root />, document.getElementById("app")!);
boot().catch((e) => { document.body.innerHTML = ""; const p = document.createElement("p"); p.className = "splash"; p.textContent = "Marquee couldn't load its library. " + e.message; document.body.append(p); });
