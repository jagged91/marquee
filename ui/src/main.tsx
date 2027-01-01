import "@fontsource-variable/big-shoulders/wght.css";
import "@fontsource-variable/instrument-sans/wght.css";
import { Component, render, type ComponentChildren } from "preact";
import { useEffect, useLayoutEffect, useRef, useState } from "preact/hooks";
import { call, on, report } from "./bridge";
import { effect } from "@preact/signals";
import { Bulbs, Clock, Empty, Glyph, Hints, howMany, sourceName, usePad, type HintSpec } from "./components";
import { current, focusFirst, onKeys, typed } from "./nav";
import { Shortcuts } from "./screens/shortcuts";
import { Mark, PlatformIcon } from "./icons";
import { depth } from "./deck";
import { deepOf, roomInk, wear, type Deep } from "./deep";
import { say } from "./words";
import { Home, low, story } from "./screens/home";
import { Intro, intro } from "./intro";
import { Air, keepSmooth, level } from "./fx";
import { GameScreen } from "./start";
import { useTint } from "./themes";
import { music, sfx } from "./sfx";
import { Needing } from "./screens/needs";
import { dismissTorrents, Torrents } from "./screens/torrents";
import { settingsAt, shown, aside, scene, playable, opening, now, recompAt, recompSetup, marking, art, asleep, boot, hero, pads, ready, scan, screen, settings, setSettings, starting, status, toasts, quick, windows, page, asking, remote, veil, fail, APP, type Screen } from "./state";
import { Apps, focusedEntry, jumpTo, lookingAt, Games, openOptions, options, ChooseEmulator, Options, Search, System, Systems } from "./screens/library";
import { setView, views } from "./screens/browse";
import { NoEmulator, part, Store, StoreDetail } from "./screens/store";
import { ShopDetail } from "./screens/shops";
import { StoreApp } from "./screens/clients";
import { MediaTab } from "./screens/media";
import { MatchNew } from "./screens/match";
import { look, RecompDetail, RecompSetup } from "./screens/recomps";
import { Files, inFolder } from "./screens/files";
import { Captures } from "./screens/captures";
import { Trophies } from "./screens/trophies";
import { Rest, resting, useRest } from "./ambient";
import { Stats } from "./screens/stats";
import { Asking, GamePage } from "./screens/game";
import { Bell, News, news } from "./screens/news";
import { QuickMenu } from "./screens/quick";
import { Settings } from "./screens/settings";
import { Clashes, lookForClashes } from "./screens/clashes";
import { OnAir, player, Player } from "./screens/player";
import "./fonts.css";
import "./styles.css";

const TABS = [["home", "Home"], ["games", "Games"], ["systems", "Systems"], ["media", "Media"], ["apps", "Apps"], ["store", "Store"], ["settings", "Settings"]] as const;

/** Recomps are a part of the store. */
effect(() => { if (screen.value.name === "recomps") { part.value = "recomps"; screen.value = { name: "store" }; } });
/** Pages that live under Apps. */
const UNDER = ["stats", "files", "captures", "trophies"];
function Bar({ go }: { go: (n: any) => void }) {
  const at = (screen.value.name === "system" ? "systems" : UNDER.includes(screen.value.name) ? "apps" : screen.value.name), p = pads.value[0], s = status.value;
  return <nav class="bar"><Glyph b="lb" />{TABS.map(([id, t]) => <button key={id} class={at === id ? "on" : ""} tabIndex={-1} onClick={() => go(id)}>{t}</button>)}<Glyph b="rb" />
    <div class="status">{!scan.value.running && <OnAir />}{scan.value.running && <span class="busy"><b>{scan.value.stage === "disks" ? `Searching, ${(scan.value.folders ?? 0).toLocaleString()} folders` : "Sorting what was found"}</b></span>}{remote.value.connected && <span class="onair" title="Remote play"><i class="fi">{"\uEC15"}</i><b translate={false}>{remote.value.streaming?.name || "Moonlight"}</b></span>}{settings.value.showBattery && p && p.battery >= 0 && p.wireless && <span title={p.name}><i class="fi">{"\uE7FC"}</i>{p.battery}%</span>}<i class="fi">{s.network === "wifi" ? "\uE701" : s.network === "ethernet" ? "\uE839" : "\uF384"}</i>{settings.value.showBattery && s.battery !== undefined && s.battery !== null && <span>{s.battery}%</span>}{settings.value.showClock && <Clock />}<Bell /></div></nav>;
}

/** Everything the background is made of at one moment. It never changes once it's up: a new one fades in on top of it. */
interface Scene { k: number; key: string; src?: string; soft?: string; whole: boolean; side: boolean; paged: boolean; deep?: Deep; tint?: string; frame?: { src: string; large: boolean; dots: boolean }; stands?: string }
/** Crossfades what's behind everything. Waits a beat so flicking through a row doesn't strobe. */
function Backdrop() {
  const [layers, setLayers] = useState<Scene[]>([]), k = useRef(0), kept = useRef<string | undefined>(undefined), [sharp, setSharp] = useState<{ src: string; is: string } | null>(null);
  const e = hero.value, name = screen.value.name, home = name === "home", s = settings.value, layout = s.homeLayout, plain = !s.backgrounds || s.contrast || name === "systems" || name === "system";
  const wide = e?.hero && e.kind !== "tool" ? art(e.hero) : undefined, own = home || name === "games" ? wide ?? (e && playable(e) ? art(e.cover) : undefined) : name === "store" ? scene.value ?? undefined : undefined;
  // Something without a picture of its own keeps the last one, except a game on Home: that gets its console.
  const src = plain ? undefined : own ?? (home && e ? undefined : kept.current);
  const sys = name === "system" ? (screen.value as { id: string }).id : name === "systems" ? lookingAt.value ?? undefined : home && !src ? e?.system ?? e?.origin : undefined, tint = useTint(home ? e : null, sys);
  const stands = !src && home && layout === "rows" && e && playable(e) ? e.system ?? e.origin ?? "pc" : undefined, dots = !!(e?.kind === "rom" && wide), game = s.theme === "game" && !s.contrast;
  const key = src ? [src, name === "games" ? "g" : name === "store" ? "p" : home ? layout : "o"].join("|") : [tint, stands, game, "room"].join("|");
  useEffect(() => { if (!src || !e?.hero || !home || e.kind === "rom" || level.value === "light" || innerWidth * devicePixelRatio < 1700) return; const t = setTimeout(() => { call<string | null>("art.sharp", { id: e.id }).then((r) => { if (r && hero.value?.id === e.id) { const i = new Image(); i.src = art(r)!; i.decode().then(() => { if (hero.value?.id === e.id) setSharp({ src, is: i.src }); }).catch(() => {}); } }).catch(() => {}); }, 900); return () => clearTimeout(t); }, [src]);
  useEffect(() => {
    let on = true; const add = (x: Omit<Scene, "k" | "key">) => { if (!on) return; wear(x.deep, home && x.whole, x.tint); setLayers((l) => (l[l.length - 1]?.key === key ? l : [...l, { ...x, k: ++k.current, key }])); };
    const t = setTimeout(async () => {
      if (!src) { add({ whole: false, side: false, paged: false, tint, stands }); return; }
      // Read and unpacked before it shows, so it never appears in pieces.
      let i = new Image(); i.crossOrigin = "anonymous"; i.src = src; try { await i.decode(); } catch { i = new Image(); i.src = src; try { await i.decode(); } catch { return; } }
      kept.current = src; const deep = deepOf(i, src), whole = !deep?.small && (home ? !!wide && layout !== "flow" : name === "store");
      add({ src, soft: deep?.soft, whole, side: home && layout === "list" && whole, paged: name === "store", deep, frame: home && layout !== "flow" && layout !== "list" && !whole ? { src, large: layout === "one", dots } : undefined });
    }, layers.length ? (home ? 180 : 420) : 0); return () => { on = false; clearTimeout(t); };
  }, [key]);
  // The ones underneath go when the new one covers them completely, never before.
  const covered = (id: number) => setLayers((l) => (l.findIndex((x) => x.k === id) > 0 ? l.slice(l.findIndex((x) => x.k === id)) : l));
  return <div class="backdrop" aria-hidden="true">{layers.map((l, i) => <div key={l.k} class={`vista ${l.src ? (l.whole ? "" : "soft") : "bare-room"} ${l.side ? "side" : ""} ${l.paged && l.whole ? "paged" : ""} ${game && home && l.whole && l.deep?.light ? "bright" : ""} ${game && home && l.whole && l.deep?.topLight ? "bright-top" : ""}`} onAnimationEnd={(ev) => { if (ev.target === ev.currentTarget) covered(l.k); }}
      style={{ ...(l.tint ? { "--room": l.tint } : {}), ...(game && l.deep ? { "--deep": l.deep.ink, "--paper": l.deep.paper } : game && !l.src && l.tint ? { "--deep": roomInk(l.tint) } : {}) }}>
      {!l.src && <span class="room" />}{!l.src && i === layers.length - 1 && level.value === "full" && <Air strength={0.8} />}
      {l.src && <div class="pic"><img src={l.whole ? l.src : l.soft ?? l.src} alt="" />{l.whole && sharp?.src === l.src && <img class="sharp" key={sharp!.is} src={sharp!.is} alt="" />}</div>}
      {l.src && <><div class="shade" />{!l.side && l.whole && !l.paged && <div class="shade low" />}</>}
      {l.frame && <div class={`framed ${l.frame.large ? "large" : ""}`}><img src={l.frame.src} class={l.frame.dots ? "dots" : ""} alt="" /></div>}{l.stands && <span class="stands"><PlatformIcon id={l.stands} /></span>}</div>)}</div>;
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
  const [search, setSearch] = useState<string | null>(null); const main = useRef<HTMLElement>(null); const sc = screen.value; const key = sc.name === "system" ? "system:" + sc.id : sc.name;
  const go = (n: Screen["name"]) => { if (n === screen.value.name) return; sfx.tab(); screen.value = { name: n } as Screen; };
  const shift = (d: number) => { const at = TABS.findIndex(([id]) => id === ((screen.value.name === "system" ? "systems" : UNDER.includes(screen.value.name) ? "apps" : screen.value.name))); go(TABS[(at + d + TABS.length) % TABS.length][0]); };
  useLayoutEffect(() => { main.current!.scrollTop = 0; hero.value = null; requestAnimationFrame(() => focusFirst()); }, [key]);
  useEffect(() => on("quick", (d) => { if (!d.from) return; setSearch(null); dismissTorrents(); news.value = false; player.value = false; options.value = null; page.value = null; asking.value = null; recompAt.value = null; recompSetup.value = null; }), []);
  useEffect(() => on("home", (d) => { if (d?.here || d?.stay && quick.value) return; setTimeout(() => { if (!current()) focusFirst(); }, 60); setSearch(null); dismissTorrents(); news.value = false; player.value = false; options.value = null; page.value = null; asking.value = null; recompAt.value = null; recompSetup.value = null; if (!document.querySelector(".welcome")) { if (screen.value.name === "home") { main.current!.scrollTo({ top: 0, behavior: "smooth" }); requestAnimationFrame(() => focusFirst(undefined, "[data-auto]")); } } }), []);
  useEffect(keepSmooth, []); useRest(); const deep = depth.value > 0, h = hero.value, left = (sc.name === "games" || sc.name === "system") && h && playable(h) ? (sc.name === "games" ? [say(sourceName(h)), howMany(h), low(story(h))].filter(Boolean).join(", ") : h.eds ? `${howMany(h)}, ${low(story(h))}` : story(h)) : aside.value || undefined;
  // Once, and only while Universal is what the player is looking at.
  const looked = useRef(false); useEffect(() => { if (looked.current || !settings.value.welcomeDone || asleep.value) return; looked.current = true; lookForClashes(); }, [settings.value.welcomeDone, asleep.value]);
  const [help, setHelp] = useState(false); useEffect(() => onKeys({ tab: (n) => { if (TABS[n] && settings.value.welcomeDone && !starting.value && !now.value) go(TABS[n][0]); }, help: () => setHelp(true) }), []);
  usePad((b) => {
    if (!settings.value.welcomeDone) return false;
    switch (b) {
      case "lb": shift(-1); return true; case "rb": shift(1); return true;
      case "menu": { const w = windows.value.find((x) => x.game) ?? windows.value[0]; sfx.select(); quick.value = { hwnd: w?.hwnd, id: w?.entry, from: false, tab: w?.game ? undefined : "power" }; return true; } case "r3": sfx.select(); news.value = true; return true; case "l3": if (screen.value.name === "games" || screen.value.name === "system") return false; sfx.select(); player.value = true; return true; case "y": sfx.select(); setSearch(typed.text); return true;
      case "x": { const e = focusedEntry(); if (e) openOptions(e); return true; }
      case "b": if (screen.value.name === "system") { sfx.back(); screen.value = { name: "systems" }; } else if (screen.value.name !== "home") { sfx.back(); screen.value = { name: "home" }; } else { main.current!.scrollTo({ top: 0, behavior: "smooth" }); focusFirst(undefined, "[data-auto]"); } return true;
    }
    return false;
  }, [], true);
  const hints: HintSpec = marking.value ? [["a", "Mark"], ["x", "Change them"], ["b", "Stop"]] : sc.name === "files" ? [["a", "Open"], ["x", "File options"], ["b", "Up"], ["menu", "Menu"]] : sc.name === "captures" ? [["a", "Open"], ["x", "Options"], ["b", "Back"], ["menu", "Menu"]] : (sc.name === "home" || sc.name === "games") && !shown.value.length || sc.name === "systems" ? [["a", "Select"], ["y", "Search"], ["menu", "Menu"]] : sc.name === "store" || sc.name === "settings" ? [["a", sc.name === "settings" ? "Select" : "Open"], ["lt+rt", "Section"], ["y", "Search"], ["b", sc.name === "store" && (part.value === "search" || part.value === "recomps" && look.value) ? "Back" : "Home"], ["menu", "Menu"]] : UNDER.includes(sc.name) ? [["a", "Select"], ["b", "Back"], ["menu", "Menu"]] : sc.name === "system" || sc.name === "games" ? [["a", settings.value.openFirst ? "Open" : "Play"], ["x", "Options"], ["view", "Filter"], ["lt+rt", "Jump"], ["y", "Search"], ["b", "Back"]] : [["a", sc.name === "home" && !settings.value.openFirst ? "Play" : "Open"], ["x", "Options"], ["y", "Search"], ["l3", "Media"], ["menu", "Menu"]];
  return <div class={`shell ${asleep.value ? "asleep" : ""}`} data-screen={sc.name} data-deep={deep ? "" : undefined}><Backdrop /><div class="stage" data-layer><Bar go={go} /><main ref={main} data-scroll="y" key="main"><div class="page" key={key}><Safe>{sc.name === "home" ? <Home /> : sc.name === "games" ? <Games /> : sc.name === "systems" ? <Systems /> : sc.name === "system" ? <System id={sc.id} /> : sc.name === "media" ? <MediaTab /> : sc.name === "apps" ? <Apps /> : sc.name === "store" ? <Store /> : sc.name === "files" ? <Files /> : sc.name === "stats" ? <Stats /> : sc.name === "captures" ? <Captures /> : sc.name === "trophies" ? <Trophies /> : <Settings />}</Safe></div></main><Hints items={hints} left={left} /></div>
    <StoreDetail /><ShopDetail /><StoreApp /><Needing /><Torrents /><RecompDetail /><RecompSetup /><MatchNew />{page.value && <GamePage key={page.value} onOptions={openOptions} />}<Asking />{search !== null && <Search start={search} onClose={() => setSearch(null)} />}{help && <Shortcuts onClose={() => setHelp(false)} />}{options.value && <Options key={options.value.id} e={options.value} />}<NoEmulator /><ChooseEmulator />{news.value && <News />}{player.value && <Player />}{quick.value && <QuickMenu key={quick.value.hwnd ?? ""} />}{settings.value.welcomeDone && <Clashes />}{!settings.value.welcomeDone && <Welcome />}{(starting.value || now.value) && <GameScreen key={(starting.value ?? now.value!.e).id} />}
    {veil.value && <div class="veil" style={{ backgroundImage: veil.value === "none" ? undefined : `url(${veil.value})` }} />}{resting.value && <Rest />}
    <div class="toasts" aria-live="polite">{toasts.value.map((t) => <div key={t.id} class={t.bad ? "bad" : ""}>{t.text}</div>)}</div></div>;
}
const APPS: Record<string, [string, string]> = { files: ["\uE8B7", "Files"], stats: ["\uE9D2", "Statistics"], captures: ["\uE722", "Captures"], trophies: ["\uE734", "Achievements"] };
/** In the main window these screens are only a way to say which app to open. */
let last: Screen = { name: "home" };
if (!APP) effect(() => { const s = screen.value; if (!UNDER.includes(s.name)) { last = s; return; } const at = jumpTo.peek(); jumpTo.value = null; screen.value = last; call("app", { name: s.name, at }).catch(fail); });
on("go", (d: { to: string; view?: any }) => { if (d.view && d.to === "settings") settingsAt.value = d.view; else if (d.view) setView("games", d.view); screen.value = { name: d.to } as Screen; });
/** One built-in app, alone in its window. Leaving it closes the window. */
function Alone() {
  const main = useRef<HTMLElement>(null), n = screen.value.name; useEffect(() => { if (n !== APP) call("app.leave", { name: APP, to: n, at: jumpTo.peek(), view: n === "games" ? views.peek().games : n === "settings" ? settingsAt.peek() : undefined }).catch(() => {}); }, [n]); useEffect(keepSmooth, []); useEffect(() => { requestAnimationFrame(() => focusFirst()); const off = on("at", (p: string) => { jumpTo.value = p; }); return off; }, []);
  usePad((b) => { if (b === "b") { sfx.back(); screen.value = { name: "apps" }; return true; } if (b === "x") { const e = focusedEntry(); if (e) openOptions(e); return true; } return b === "menu" || b === "y" || b === "lb" || b === "rb"; }, [], true);
  const hints: HintSpec = APP === "files" ? inFolder.value ? [["a", "Open"], ["x", "File options"], ["b", "Up"]] : [["a", "Open"], ["b", "Close"]] : APP === "captures" ? [["a", "Open"], ["x", "Options"], ["b", "Close"]] : [["a", "Select"], ["b", "Close"]];
  return <div class={`shell ${asleep.value ? "asleep" : ""}`} data-app={APP!} data-screen={APP!}><Backdrop /><div class="stage" data-layer><nav class="appbar"><i class="fi">{APPS[APP!][0]}</i><b>{APPS[APP!][1]}</b><div class="status">{settings.value.showClock && <Clock />}</div></nav><main ref={main} data-scroll="y"><div class="page"><Safe>{APP === "files" ? <Files /> : APP === "stats" ? <Stats /> : APP === "captures" ? <Captures /> : <Trophies />}</Safe></div></main><Hints items={hints} left={aside.value || undefined} /></div>
    <RecompDetail /><RecompSetup />{page.value && <GamePage key={page.value} onOptions={openOptions} />}{options.value && <Options key={options.value.id} e={options.value} />}<Asking /><div class="toasts" aria-live="polite">{toasts.value.map((t) => <div key={t.id} class={t.bad ? "bad" : ""}>{t.text}</div>)}</div></div>;
}
function Root() { if (APP) return ready.value ? <Alone /> : <div class="splash"><Bulbs /></div>; return <>{ready.value ? <App /> : !opening.value && <div class="splash"><Wordmark /></div>}{opening.value && <Intro key="open" src={opening.value} onDone={() => { opening.value = null; if (!asleep.value) music.play(); setTimeout(() => focusFirst(), 0); }} />}{intro.value && <Intro key="try" src={intro.value} onDone={() => { intro.value = null; }} />}</>; }
render(<Root />, document.getElementById("app")!);
if (APP) { screen.value = { name: APP } as Screen; jumpTo.value = new URLSearchParams(location.search).get("at"); }
boot().catch((e) => { document.body.innerHTML = ""; const p = document.createElement("p"); p.className = "splash"; p.textContent = "Universal couldn't load its library. " + e.message; document.body.append(p); });
