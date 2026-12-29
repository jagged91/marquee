import "@fontsource-variable/big-shoulders/wght.css";
import "@fontsource-variable/instrument-sans/wght.css";
import { Component, render, type ComponentChildren } from "preact";
import { useEffect, useLayoutEffect, useRef, useState } from "preact/hooks";
import { call, on, report } from "./bridge";
import { effect } from "@preact/signals";
import { Bulbs, Clock, Empty, Glyph, Hints, usePad, type HintSpec } from "./components";
import { current, focusFirst } from "./nav";
import { Mark } from "./icons";
import { Intro, intro } from "./intro";
import { Air, keepSmooth, level } from "./fx";
import { Starting } from "./start";
import { useTint } from "./themes";
import { music, sfx } from "./sfx";
import { vista, opening, recompAt, recompSetup, marking, art, asleep, boot, hero, jobs, pads, ready, scan, screen, settings, setSettings, starting, status, toasts, working, quick, windows, page, asking, media, remote, veil, fail, APP, type Screen } from "./state";
import { Apps, focusedEntry, jumpTo, lookingAt, Games, Home, openOptions, options, ChooseEmulator, Options, Search, System, Systems } from "./screens/library";
import { NoEmulator, Store, StoreDetail, stageText } from "./screens/store";
import { RecompDetail, Recomps, RecompSetup, recompStage } from "./screens/recomps";
import { Files } from "./screens/files";
import { Captures, Trophies } from "./screens/captures";
import { Rest, resting, useRest } from "./ambient";
import { Stats } from "./screens/stats";
import { Asking, GamePage } from "./screens/game";
import { QuickMenu } from "./screens/quick";
import { Settings } from "./screens/settings";
import { Clashes, lookForClashes } from "./screens/clashes";
import "./fonts.css";
import "./styles.css";

const TABS = [["home", "Home"], ["games", "Games"], ["systems", "Systems"], ["recomps", "Recomps"], ["apps", "Apps"], ["store", "Store"], ["settings", "Settings"]] as const;

/** Pages that live under Apps. */
const UNDER = ["stats", "files", "captures", "trophies"];
function Bar({ go }: { go: (n: any) => void }) {
  const at = (screen.value.name === "system" ? "systems" : UNDER.includes(screen.value.name) ? "apps" : screen.value.name), p = pads.value[0], s = status.value, j = Object.values(jobs.value).find((x) => !x.error && x.stage !== "done");
  return <nav class="bar"><Glyph b="lb" />{TABS.map(([id, t]) => <button key={id} class={at === id ? "on" : ""} tabIndex={-1} onClick={() => go(id)}>{t}</button>)}<Glyph b="rb" />
    <div class="status">{media.value?.plays && <span class="onair"><i class="fi">{"\uE8D6"}</i><b translate={false}>{media.value.title}</b></span>}{j ? <span class="busy">{j.name}: {j.repo.startsWith("recomp:") ? recompStage(j) : stageText(j)}</span> : scan.value.running && <span class="busy">{scan.value.stage === "disks" ? `Searching, ${(scan.value.folders ?? 0).toLocaleString()} folders` : "Sorting what was found"}</span>}{remote.value.connected && <span class="onair" title="Remote play"><i class="fi">{"\uEC15"}</i><b translate={false}>{remote.value.streaming?.name || "Moonlight"}</b></span>}{settings.value.showBattery && p && p.battery >= 0 && p.wireless && <span title={p.name}><i class="fi">{"\uE7FC"}</i>{p.battery}%</span>}<i class="fi">{s.network === "wifi" ? "\uE701" : s.network === "ethernet" ? "\uE839" : "\uF384"}</i>{settings.value.showBattery && s.battery !== undefined && s.battery !== null && <span>{s.battery}%</span>}{settings.value.showClock && <Clock />}</div></nav>;
}

/** Small art becomes soft color. Blurred once at a small size, since a live blur over the whole screen costs frames on every move. */
const softs = new Map<string, string>();
function softened(i: HTMLImageElement, key: string): string | undefined {
  try {
    const had = softs.get(key); if (had) return had;
    const c = document.createElement("canvas"), w = (c.width = 160), h = (c.height = 90), g = c.getContext("2d", { willReadFrequently: true })!, k = Math.max(w / i.naturalWidth, h / i.naturalHeight) * 1.35, iw = i.naturalWidth * k, ih = i.naturalHeight * k;
    g.filter = "blur(11px) saturate(1.3) brightness(.8)"; g.drawImage(i, (w - iw) / 2, (h - ih) * 0.3, iw, ih); const url = c.toDataURL("image/jpeg", 0.92); if (softs.size > 200) softs.clear(); softs.set(key, url); return url;
  } catch { return undefined; }
}
/** Crossfades artwork behind everything. Waits a beat so flicking through a row doesn't strobe. */
function Backdrop() {
  const [layers, set] = useState<{ k: number; src?: string; soft?: string; out?: boolean; small?: boolean }[]>([]); const k = useRef(0); const e = hero.value; const on = screen.value.name === "home"; const src = on && settings.value.backgrounds && e?.hero ? art(e.hero) : undefined; const soft = e?.kind === "rom", [sharp, setSharp] = useState<string | null>(null);
  // Someone who stops on a game gets its picture at full size.
  useEffect(() => { setSharp(null); if (!src || !e || soft || level.value === "light" || innerWidth * devicePixelRatio < 1700) return; const t = setTimeout(() => { call<string | null>("art.sharp", { id: e.id }).then((r) => { if (r && hero.value?.id === e.id) { const i = new Image(); i.src = art(r)!; i.decode().then(() => { if (hero.value?.id === e.id) setSharp(i.src); }).catch(() => {}); } }).catch(() => {}); }, 650); return () => clearTimeout(t); }, [src]);
  useEffect(() => { let gone = 0; const t = setTimeout(() => { if (!src) { set((l) => l.slice(-1).map((x) => ({ ...x, out: true }))); gone = window.setTimeout(() => set([]), 520); return; } const i = new Image(); i.crossOrigin = "anonymous"; i.onload = () => { const small = i.naturalWidth < 1000; vista.value = { src, clear: !small }; const soft = small ? softened(i, src) : undefined; set((l) => [...l.slice(-1), { k: ++k.current, src, soft, small: small && !soft }].filter((x) => !x.out)); }; i.onerror = () => { if (i.crossOrigin) { i.removeAttribute("crossorigin"); i.src = src; } }; i.src = src; }, 220); return () => { clearTimeout(t); clearTimeout(gone); }; }, [src]);
  const tint = useTint(on ? e : null, screen.value.name === "system" ? (screen.value as { id: string }).id : screen.value.name === "systems" ? lookingAt.value ?? undefined : undefined);
  const between = !!src && layers.length > 0 && layers[layers.length - 1].src !== src;
  return <div class={`backdrop ${tint ? "tinted" : ""} ${between ? "between" : ""}`} style={tint ? { "--room": tint } : undefined} aria-hidden="true"><span class="room" />{layers.map((l, i) => <div key={l.k} class={`${l.out || i < layers.length - 1 ? "out" : ""} ${l.small ? "small" : ""}`} style={l.src ? { backgroundImage: `url(${l.soft ?? l.src})` } : undefined} />)}{sharp && <div class="sharp" key={sharp} style={{ backgroundImage: `url(${sharp})` }} />}{level.value === "full" && <Air strength={on ? (src ? 0.55 : 1) : 0.8} />}</div>;
}

const Wordmark = () => <h1 class="wordmark" aria-label="Universal"><Mark /><span translate={false}>niversal</span></h1>;
function Welcome() {
  const go = (full: boolean) => { setSettings({ welcomeDone: true }); if (full) call("scan", { full: true }); };
  return <div class="welcome" data-layer><Wordmark /><p>Every game on this PC, in one place, from the couch.</p><div class="keys"><span><Glyph b="a" />Play</span><span><Glyph b="x" />Options</span><span><Glyph b="y" />Search</span><span><b class="homebtn" />Quick menu, from anywhere</span></div><p class="small">When an app needs a mouse, a pointer appears. Left stick moves it, <Glyph b="a" /> clicks, <Glyph b="y" /> opens a keyboard.</p><div><button class="big" data-f data-auto onClick={() => go(true)}>Find my games</button><button class="big ghost" data-f onClick={() => go(false)}>Look around first</button></div></div>;
}

/** One broken screen shouldn't take the rest with it. */
class Safe extends Component<{ children: ComponentChildren }, { bad: boolean }> {
  state = { bad: false }; componentDidCatch(e: unknown) { report(e); this.setState({ bad: true }); }
  render() { return this.state.bad ? <Empty title="This page didn't load" body="The rest of Universal still works. A report from Settings, under This PC, helps to fix it."><button class="big" data-f data-auto onClick={() => this.setState({ bad: false })}>Try again</button></Empty> : this.props.children; }
}
function App() {
  const [search, setSearch] = useState(false); const main = useRef<HTMLElement>(null); const sc = screen.value; const key = sc.name === "system" ? "system:" + sc.id : sc.name;
  const go = (n: Screen["name"]) => { if (n === screen.value.name) return; sfx.tab(); screen.value = { name: n } as Screen; };
  const shift = (d: number) => { const at = TABS.findIndex(([id]) => id === ((screen.value.name === "system" ? "systems" : UNDER.includes(screen.value.name) ? "apps" : screen.value.name))); go(TABS[(at + d + TABS.length) % TABS.length][0]); };
  useLayoutEffect(() => { main.current!.scrollTop = 0; hero.value = null; requestAnimationFrame(() => focusFirst()); }, [key]);
  useEffect(() => on("quick", (d) => { if (!d.from) return; setSearch(false); options.value = null; page.value = null; asking.value = null; recompAt.value = null; recompSetup.value = null; }), []);
  useEffect(() => on("home", (d) => { if (d?.here) return; setTimeout(() => { if (!current()) focusFirst(); }, 60); setSearch(false); options.value = null; page.value = null; asking.value = null; recompAt.value = null; recompSetup.value = null; if (!document.querySelector(".welcome")) { if (screen.value.name === "home") { main.current!.scrollTo({ top: 0, behavior: "smooth" }); requestAnimationFrame(() => focusFirst(undefined, "[data-auto]")); } } }), []);
  useEffect(keepSmooth, []); useRest(); const [deep, setDeep] = useState(false);
  useEffect(() => { if (settings.value.welcomeDone) lookForClashes(); }, [settings.value.welcomeDone, windows.value.some((w) => /^steam/i.test(w.exe) && w.title.includes("Big Picture"))]);
  usePad((b) => {
    if (starting.value) { if (b === "b") { sfx.back(); starting.value = null; call("launch.leave"); } return true; }
    if (!settings.value.welcomeDone) return false;
    switch (b) {
      case "lb": shift(-1); return true; case "rb": shift(1); return true;
      case "menu": { const w = windows.value.find((x) => x.game) ?? windows.value[0]; sfx.select(); quick.value = { hwnd: w?.hwnd, id: w?.entry, from: false }; return true; } case "y": sfx.select(); setSearch(true); return true;
      case "x": { const e = focusedEntry(); if (e) openOptions(e); return true; }
      case "b": if (screen.value.name === "system") { sfx.back(); screen.value = { name: "systems" }; } else if (screen.value.name !== "home") { sfx.back(); screen.value = { name: "home" }; } else { main.current!.scrollTo({ top: 0, behavior: "smooth" }); focusFirst(undefined, "[data-auto]"); } return true;
    }
    return false;
  }, []);
  const hints: HintSpec = marking.value ? [["a", "Mark"], ["x", "Change them"], ["b", "Stop"]] : sc.name === "files" ? [["a", "Open"], ["x", "File options"], ["b", "Up"], ["menu", "Menu"]] : sc.name === "captures" ? [["a", "Open"], ["x", "Options"], ["b", "Back"], ["menu", "Menu"]] : sc.name === "store" || sc.name === "recomps" || sc.name === "settings" ? [["a", "Select"], ["y", "Search"], ["b", "Home"], ["menu", "Menu"]] : sc.name === "system" || sc.name === "games" ? [["a", settings.value.openFirst ? "Open" : "Play"], ["x", "Options"], ["view", "Filter"], ["lt+rt", "Jump"], ["y", "Search"], ["b", "Back"]] : [["a", "Open"], ["x", "Options"], ["y", "Search"], ["menu", "Menu"]];
  return <div class={`shell ${asleep.value ? "asleep" : ""}`} data-screen={sc.name} data-deep={deep && sc.name === "home" ? "" : undefined}><Backdrop /><div class="stage" data-layer><Bar go={go} /><main ref={main} data-scroll="y" key="main" onScroll={(ev) => { const d = ev.currentTarget.scrollTop > innerHeight * 0.12; if (d !== deep) setDeep(d); }}><div class="page" key={key}><Safe>{sc.name === "home" ? <Home /> : sc.name === "games" ? <Games /> : sc.name === "systems" ? <Systems /> : sc.name === "system" ? <System id={sc.id} /> : sc.name === "apps" ? <Apps /> : sc.name === "store" ? <Store /> : sc.name === "recomps" ? <Recomps /> : sc.name === "files" ? <Files /> : sc.name === "stats" ? <Stats /> : sc.name === "captures" ? <Captures /> : sc.name === "trophies" ? <Trophies /> : <Settings />}</Safe></div></main><Hints items={hints} /></div>
    <StoreDetail /><RecompDetail /><RecompSetup />{page.value && <GamePage key={page.value} onOptions={openOptions} />}<Asking />{search && <Search onClose={() => setSearch(false)} />}{options.value && <Options key={options.value.id} e={options.value} />}<NoEmulator /><ChooseEmulator />{quick.value && <QuickMenu key={quick.value.hwnd ?? ""} />}{settings.value.welcomeDone && <Clashes />}{!settings.value.welcomeDone && <Welcome />}{starting.value && <Starting key={starting.value.id} e={starting.value} note={working.value} />}
    {veil.value && <div class="veil" style={{ backgroundImage: veil.value === "none" ? undefined : `url(${veil.value})` }} />}{resting.value && <Rest />}
    <div class="toasts" aria-live="polite">{toasts.value.map((t) => <div key={t.id} class={t.bad ? "bad" : ""}>{t.text}</div>)}</div></div>;
}
const APPS: Record<string, [string, string]> = { files: ["\uE8B7", "Files"], stats: ["\uE9D2", "Statistics"], captures: ["\uE722", "Captures"], trophies: ["\uE734", "Achievements"] };
/** In the main window these screens are only a way to say which app to open. */
let last: Screen = { name: "home" };
if (!APP) effect(() => { const s = screen.value; if (!UNDER.includes(s.name)) { last = s; return; } const at = jumpTo.peek(); jumpTo.value = null; screen.value = last; call("app", { name: s.name, at }).catch(fail); });
/** One built-in app, alone in its window. Leaving it closes the window. */
function Alone() {
  const main = useRef<HTMLElement>(null), n = screen.value.name; useEffect(() => { if (n !== APP) call("app.leave", { name: APP, to: n }).catch(() => {}); }, [n]); useEffect(keepSmooth, []); useEffect(() => { requestAnimationFrame(() => focusFirst()); const off = on("at", (p: string) => { jumpTo.value = p; }); return off; }, []);
  usePad((b) => { if (b === "b") { sfx.back(); screen.value = { name: "apps" }; return true; } if (b === "x") { const e = focusedEntry(); if (e) openOptions(e); return true; } return b === "menu" || b === "y" || b === "lb" || b === "rb"; }, []);
  const hints: HintSpec = APP === "files" ? [["a", "Open"], ["x", "File options"], ["b", "Up"]] : APP === "captures" ? [["a", "Open"], ["x", "Options"], ["b", "Close"]] : [["a", "Select"], ["b", "Close"]];
  return <div class={`shell ${asleep.value ? "asleep" : ""}`} data-app={APP!} data-screen={APP!}><Backdrop /><div class="stage" data-layer><nav class="appbar"><i class="fi">{APPS[APP!][0]}</i><b>{APPS[APP!][1]}</b><div class="status">{settings.value.showClock && <Clock />}</div></nav><main ref={main} data-scroll="y"><div class="page"><Safe>{APP === "files" ? <Files /> : APP === "stats" ? <Stats /> : APP === "captures" ? <Captures /> : <Trophies />}</Safe></div></main><Hints items={hints} /></div>
    {page.value && <GamePage key={page.value} onOptions={openOptions} />}{options.value && <Options key={options.value.id} e={options.value} />}<Asking /><div class="toasts" aria-live="polite">{toasts.value.map((t) => <div key={t.id} class={t.bad ? "bad" : ""}>{t.text}</div>)}</div></div>;
}
function Root() { if (APP) return ready.value ? <Alone /> : <div class="splash"><Bulbs /></div>; return <>{ready.value ? <App /> : !opening.value && <div class="splash"><Wordmark /></div>}{opening.value && <Intro key="open" src={opening.value} onDone={() => { opening.value = null; if (!asleep.value) music.play(); setTimeout(() => focusFirst(), 0); }} />}{intro.value && <Intro key="try" src={intro.value} onDone={() => { intro.value = null; }} />}</>; }
render(<Root />, document.getElementById("app")!);
if (APP) { screen.value = { name: APP } as Screen; jumpTo.value = new URLSearchParams(location.search).get("at"); }
boot().catch((e) => { document.body.innerHTML = ""; const p = document.createElement("p"); p.className = "splash"; p.textContent = "Universal couldn't load its library. " + e.message; document.body.append(p); });
