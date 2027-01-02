import type { ComponentChildren } from "preact";
import { createPortal } from "preact/compat";
import { useEffect, useLayoutEffect, useRef, useState } from "preact/hooks";
import { call } from "./bridge";
import { focus, focusFirst, pushFloor, restore, pushHandler, using, type Button } from "./nav";
import { PlatformIcon } from "./icons";
import { sfx } from "./sfx";
import { columns, POSTER, remPx, sized } from "./deck";
import { useColor } from "./themes";
import { say } from "./words";
import { art, family, hero, launch, press, letter, playable, settings, sysById, want, type Entry } from "./state";

const LABEL: Record<string, Record<string, string>> = {
  xbox: { a: "A", b: "B", x: "X", y: "Y", lb: "LB", rb: "RB", lt: "LT", rt: "RT", menu: "☰", view: "⧉" },
  playstation: { a: "✕", b: "○", x: "□", y: "△", lb: "L1", rb: "R1", lt: "L2", rt: "R2", menu: "☰", view: "Create" },
  nintendo: { a: "B", b: "A", x: "Y", y: "X", lb: "L", rb: "R", lt: "ZL", rt: "ZR", menu: "+", view: "−" },
};
const STICKS: Record<string, string> = { l3: "LS", r3: "RS" };
/** The same buttons on a keyboard. */
export const KEYS: Record<string, string> = { a: "Enter", b: "Esc", x: "F2", y: "/", lb: "Shift Tab", rb: "Tab", lt: "Page Up", rt: "Page Down", menu: "F1", view: "F4", l3: "F6", r3: "F8" };
export const Glyph = ({ b }: { b: string }) => using.value === "keys" ? KEYS[b] ? <span class="glyph pill key" translate={false} data-b={b}>{KEYS[b]}</span> : null : <span class={`glyph ${b.length > 1 ? "pill" : ""}`} data-pad={family.value} data-b={b}>{b === "menu" && family.value !== "nintendo" ? <i class="fi">{"\uE700"}</i> : b === "view" && family.value === "xbox" ? <i class="fi">{"\uE7C4"}</i> : STICKS[b] ? (family.value === "playstation" ? b.toUpperCase() : STICKS[b]) : LABEL[family.value][b]}</span>;
export type HintSpec = [string, string][];
export const Hints = ({ items, left }: { items: HintSpec; left?: string }) => <footer class="hints">{left && <span class="left">{left}</span>}{items.map(([b, t]) => <span key={b}>{b.split("+").map((x) => <Glyph key={x} b={x} />)}{t}</span>)}</footer>;

/** The newest listener hears a button first. `last` is for the shell around a page: it listens from before the page does, so the page goes first. */
export function usePad(h: (b: Button, repeat: boolean) => boolean | void, deps: unknown[] = [], last = false) {
  const ref = useRef(h); ref.current = h;
  (last ? useLayoutEffect : useEffect)(() => pushHandler((b, r) => ref.current(b, r)), deps);
}

const SOURCE: Record<string, string> = { steam: "Steam", epic: "Epic", gog: "GOG", ea: "EA", ubisoft: "Ubisoft", amazon: "Amazon Games", itch: "itch.io", humble: "Humble", rockstar: "Rockstar", riot: "Riot Games", legacy: "Legacy Games", battlenet: "Battle.net", xbox: "Xbox", github: "Store", recomp: "Recomp", rom: "ROM", pc: "PC", startmenu: "PC", msstore: "Microsoft Store" };
export const storeName = (s: string) => SOURCE[s] ?? s;
export const sourceName = (e: Entry) => (e.kind === "rom" ? sysById.value.get(e.system!)?.name ?? "ROM" : e.kind === "port" ? (e.origin && sysById.value.has(e.origin) ? `${sysById.value.get(e.origin)!.name}, rebuilt for PC` : "Rebuilt for PC") : SOURCE[e.source] ?? e.source);
/** The name, as its own artwork when there is some. */
export function GameName({ e, bright }: { e: Entry; bright?: boolean }) {
  const [lost, setLost] = useState(false), src = e.logo && settings.value.logos ? art(e.logo) : undefined; useEffect(() => setLost(false), [src, bright]);
  if (!src || lost) return <h1 translate={false} data-long={sized(e.name)}>{e.name}</h1>;
  return <h1 class="logo" aria-label={e.name}><img key={src + !!bright} src={src} crossOrigin="anonymous" alt="" onLoad={(ev) => setLost(blends(ev.currentTarget, !!bright))} onError={() => setLost(true)} /></h1>;
}
/** A black logo on a dark page, or a white one on a bright picture, can't be read. Then the plain name is better. */
function blends(i: HTMLImageElement, bright: boolean) {
  try {
    const c = document.createElement("canvas"), g = c.getContext("2d", { willReadFrequently: true })!; c.width = 48; c.height = 24; g.drawImage(i, 0, 0, 48, 24); const p = g.getImageData(0, 0, 48, 24).data; let all = 0, same = 0;
    for (let k = 0; k < p.length; k += 4) if (p[k + 3] > 90) { const l = 0.2126 * p[k] + 0.7152 * p[k + 1] + 0.0722 * p[k + 2]; all++; if (bright ? l > 205 : l < 62) same++; }
    return all > 0 && same / all > 0.5;
  } catch { return false; }
}
/** Where it comes from, with that platform's icon. */
export const From = ({ e }: { e: Entry }) => { const id = e.kind === "rom" ? e.system : e.kind === "port" ? e.origin ?? "pc" : playable(e) ? "pc" : undefined; return <span class="from">{id && <PlatformIcon id={id} />}{sourceName(e)}</span>; };
/** How many editions there are, when there's more than one. */
export const howMany = (e: Entry) => (e.eds ? say("{0} editions").replace("{0}", String(e.eds.length)) : "");
export const Count = ({ e }: { e: Entry }) => (e.eds ? <span class="eds">{howMany(e)}</span> : null);
/** Games are played. Everything else is opened and used. */
export function usedFor(s: number) { if (s < 60) return ""; const m = Math.round(s / 60); return m < 60 ? `${m} min of use` : `${m / 60 < 10 ? (m / 60).toLocaleString(undefined, { maximumFractionDigits: 1 }) : Math.round(m / 60).toLocaleString()} hours of use`; }
export function opened(iso?: string) {
  if (!iso) return ""; const at = new Date(iso), d = (Date.now() - at.getTime()) / 86400000;
  return d < 1 && at.getDate() === new Date().getDate() ? "Opened today" : d < 2 ? "Opened yesterday" : d < 14 ? `Opened ${Math.floor(d)} days ago` : `Last opened ${at.toLocaleDateString(undefined, { month: "short", day: "numeric", year: d > 300 ? "numeric" : undefined })}`;
}
export function playedFor(s: number) { if (s < 60) return ""; const m = Math.round(s / 60); return m < 60 ? `${m} min played` : `${m / 60 < 10 ? (m / 60).toLocaleString(undefined, { maximumFractionDigits: 1 }) : Math.round(m / 60).toLocaleString()} hours played`; }
export function ago(iso?: string) {
  if (!iso) return ""; const d = (Date.now() - new Date(iso).getTime()) / 86400000;
  return d < 1 && new Date(iso).getDate() === new Date().getDate() ? "Played today" : d < 2 ? "Played yesterday" : d < 14 ? `Played ${Math.floor(d)} days ago` : `Last played ${new Date(iso).toLocaleDateString(undefined, { month: "short", day: "numeric", year: d > 300 ? "numeric" : undefined })}`;
}

function hue(s: string) { let h = 0; for (const c of s) h = (h * 31 + c.charCodeAt(0)) >>> 0; return h % 360; }
export function tint(e: Entry) { const c = (e.system ?? e.origin) && sysById.value.get((e.system ?? e.origin)!)?.color; return c ? c : `hsl(${hue(e.name)} 34% 34%)`; }

/** Box art, or a printed-looking stand-in when there isn't any. */
export function Cover({ e }: { e: Entry }) {
  useEffect(() => want(e), [e.id]);
  const [bad, setBad] = useState(false), [odd, setOdd] = useState(false);
  // Boxes come in every shape. One that's close to the tile fills it; any other is shown whole, over a blurred copy of itself.
  const fit = (i: HTMLImageElement) => { const r = i.naturalWidth / i.naturalHeight, at = i.clientWidth / i.clientHeight; if (r && at) setOdd(Math.abs(Math.log(r / at)) > 0.06); };
  if (e.cover && !bad) return <>{odd && <span class="glow"><img src={art(e.cover)} alt="" /></span>}<img class={odd ? "box" : ""} src={art(e.cover)} alt="" loading="lazy" onLoad={(ev) => fit(ev.currentTarget)} onError={() => setBad(true)} /></>;
  return (
    <div class="stand-in" style={{ "--tint": tint(e) }}>
      {e.icon ? <img class="icon" src={art(e.icon)} alt="" /> : <PlatformIcon id={e.system ?? e.origin ?? "pc"} />}
    </div>
  );
}

export function Card({ e, onOptions, wide, auto, style, i, onPlay, marked }: { marked?: boolean; e: Entry; onOptions?: (e: Entry) => void; wide?: boolean; auto?: boolean; style?: any; i?: number; onPlay?: (e: Entry) => void }) {
  const tile = !playable(e);
  return (
    <button class={`card ${tile ? "tile" : ""} ${e.kind === "port" ? "port" : ""} ${wide ? "wide" : ""} ${e.installed ? "" : "away"} ${marked ? "marked" : ""}`} data-f data-id={e.id} data-i={i} data-auto={auto ? "" : undefined} style={style}
      onFocus={() => { hero.value = e; }} onClick={() => (onPlay ?? (tile ? launch : press))(e)} onContextMenu={(ev) => { ev.preventDefault(); onOptions?.(e); }} aria-label={e.name}>
      <span class="art">{tile ? <AppFace e={e} /> : wide && e.hero && e.kind !== "rom" ? <><img src={art(e.hero)} alt="" /><em translate={false}>{e.name}</em></> : <Cover e={e} />}{e.kind === "port" && <span class="port-mark" aria-label="Rebuilt for PC">{e.origin && <PlatformIcon id={e.origin} />}<PlatformIcon id="pc" /></span>}{!e.installed && <i class="badge"><i class="fi">{"\uE896"}</i></i>}{e.fav && !marked && <i class="fav"><i class="fi">{"\uEB52"}</i></i>}{marked && <i class="tick">✓</i>}</span>
      <span class="name" translate={false}>{e.name}</span>
    </button>
  );
}
export function AppFace({ e }: { e: Entry }) {
  useEffect(() => want(e), [e.id]);
  const c = useColor(art(e.icon) ?? undefined);
  return <Case kind={e.kind === "launcher" ? "Launcher" : e.kind === "emulator" ? "Emulator" : "App"} tint={c ?? (e.icon ? undefined : tint(e))}>{e.icon ? <img class="icon" src={art(e.icon)} alt="" /> : <span class="initial">{e.name[0]}</span>}</Case>;
}
/** Apps come in a case too, so they sit on the shelf like everything else. The band says what's inside. */
export const Case = ({ kind, tint, children }: { kind: string; tint?: string; children: ComponentChildren }) => <span class="case" style={tint ? { "--tint": tint } : undefined}><b>{kind}</b><span>{children}</span></span>;

/** Facts in columns: a quiet name with the answer under it. */
export const Facts = ({ of }: { of: [string, ComponentChildren][] }) => <div class="factlist" data-f tabIndex={-1}>{of.filter((x) => x[1]).map(([t, v]) => <span key={t}><small>{t}</small>{v}</span>)}</div>;
/** A download or a build, in the place of the button that started it. */
/** The bar on its own. It always moves, also when nobody knows how far along it is, so a long step never looks like a frozen screen. */
export const Working = ({ part }: { part: number | null }) => <i class={`meter ${part === null ? "" : "works"}`} role="progressbar" aria-valuenow={part === null ? undefined : Math.floor(part * 100)}><u class={part === null ? "unsure" : ""} style={{ width: (part === null ? 34 : part * 100) + "%" }} /></i>;
export const Doing = ({ text, part, onClick }: { text: string; part: number | null; onClick?: () => void }) => <button class="go main doing" data-f data-auto onClick={onClick}><span><b>{text}</b>{part !== null && <em>{Math.floor(part * 100)}%</em>}</span><i class="meter"><u class={part === null ? "unsure" : ""} style={{ width: (part === null ? 34 : part * 100) + "%" }} /></i></button>;
export function Grid({ items, onOptions, kind = "poster", onPlay, marked }: { marked?: Set<string>; items: Entry[]; onOptions: (e: Entry) => void; kind?: "poster" | "square" | "wide" | "tile"; onPlay?: (e: Entry) => void }) {
  const box = useRef<HTMLDivElement>(null); const [m, setM] = useState({ cols: 6, w: 0, h: 0, top: 0, view: 0, gap: 0 }); const wantFocus = useRef(-1);
  const scroller = () => box.current?.closest<HTMLElement>("[data-scroll=y]");
  useLayoutEffect(() => {
    const el = box.current!, sc = scroller()!;
    const measure = () => {
      const rem = remPx(), many = settings.value.perRow, names = settings.value.showNames ? rem * 5.35 : 0, { cols, w, gap } = columns(el.clientWidth, kind === "wide" ? Math.max(3, Math.round(many * 0.75)) : many, rem * 9);
      setM((o) => { const n = { cols, w, h: w * (kind === "wide" ? 0.7143 : kind === "square" ? 1 : POSTER) + names + rem * 4.4, top: sc.scrollTop - (el.offsetTop - sc.offsetTop), view: sc.clientHeight, gap }; return o.cols === n.cols && o.w === n.w && Math.abs(o.top - n.top) < 40 && o.view === n.view ? o : n; });
    };
    measure(); sc.addEventListener("scroll", measure, { passive: true }); const ro = new ResizeObserver(measure); ro.observe(el);
    return () => { sc.removeEventListener("scroll", measure); ro.disconnect(); };
  }, [kind, settings.value.perRow, settings.value.showNames, settings.value.textSize]);
  useLayoutEffect(() => { if (wantFocus.current >= 0) { const el = box.current?.querySelector<HTMLElement>(`[data-i="${wantFocus.current}"]`); if (el) { wantFocus.current = -1; focus(el, true); } } });

  const jump = (to: number) => { wantFocus.current = to; const sc = scroller()!; sc.scrollTo({ top: box.current!.offsetTop - sc.offsetTop + Math.floor(to / m.cols) * m.h - sc.clientHeight * 0.25, behavior: "instant" }); setM((o) => ({ ...o, top: o.top + 0.01 })); };
  // A different list under the same place: stay with the game you were on, or as near as it gets.
  const was = useRef({ id: "", i: 0 });
  useLayoutEffect(() => { const el = document.activeElement as HTMLElement | null; if (el && box.current!.contains(el)) { if (Number(el.dataset.i) !== was.current.i) { focus(el, true); was.current.i = Number(el.dataset.i); } return; } if (!was.current.id || document.activeElement !== document.body || !items.length || document.querySelector(".scrim")) return; const i = items.findIndex((e) => e.id === was.current.id); jump(i >= 0 ? i : Math.min(was.current.i, items.length - 1)); }, [items]);
  usePad((b) => {
    if (b !== "lt" && b !== "rt") return false;
    const at = Number((document.activeElement as HTMLElement)?.dataset?.i ?? 0); if (!items.length) return true;
    const here = letter(items[at] ?? items[0]); let to = at;
    if (b === "rt") { while (to < items.length - 1 && letter(items[to]) === here) to++; }
    else { while (to > 0 && letter(items[to]) === here) to--; const l = letter(items[to]); while (to > 0 && letter(items[to - 1]) === l) to--; }
    sfx.tab(); jump(to);
    return true;
  }, [items, m.cols, m.h]);

  const first = Math.max(0, Math.floor(m.top / m.h) - 2) * m.cols, last = m.h ? Math.min(items.length, (Math.ceil((m.top + m.view) / m.h) + 2) * m.cols) : 0;
  return (
    <div class={`grid of-${kind}`} ref={box} onFocusCapture={(ev) => { const d = (ev.target as HTMLElement).dataset; if (d.id) was.current = { id: d.id, i: Number(d.i) }; }} style={{ height: Math.ceil(items.length / m.cols) * m.h + "px" }}>
      {m.w > 0 && items.slice(first, last).map((e, k) => { const i = first + k; return <Card key={e.game ?? e.id} e={e} i={i} onOptions={onOptions} onPlay={onPlay} marked={marked?.has(e.id)} auto={i === 0} style={{ position: "absolute", width: m.w + "px", transform: `translate(${(i % m.cols) * (m.w + m.gap)}px, ${Math.floor(i / m.cols) * m.h}px)` }} />; })}
    </div>
  );
}

/** Going from one sheet to the next changes what's in it. The sheet itself stays where it is. */
const trail: string[] = []; let closed = 0, wasSide = false;
function arrive(label: string, side: boolean): "" | "next" | "back" {
  const open = document.querySelectorAll(".scrim").length > 0, joined = side === wasSide && (open || performance.now() - closed < 160); wasSide = side;
  if (!open && performance.now() - closed >= 160) trail.length = 0;
  const back = trail.length > 1 && trail[trail.length - 2] === label; if (back) trail.pop(); else if (trail[trail.length - 1] !== label) trail.push(label); return !joined ? "" : back ? "back" : "next";
}
/** A layer that takes over the controller until closed. */
export function Sheet({ children, onClose, side, label, hints, ask, page, behind, left, drawer, pad }: { /** Slides in from the right, or the left, over part of the page. */ drawer?: boolean | "left"; pad?: (b: Button) => boolean; ask?: boolean; page?: boolean; behind?: ComponentChildren; left?: string; children: ComponentChildren; onClose: () => void; side?: boolean; label: string; hints?: HintSpec }) {
  const ref = useRef<HTMLDivElement>(null);
  const [how] = useState(() => arrive(label, !!side)), born = useRef(performance.now()); useLayoutEffect(() => { const off = pushFloor(); return () => { off(); closed = performance.now(); }; }, []);
  useLayoutEffect(() => { const back = document.activeElement as HTMLElement | null; focusFirst(ref.current!); return () => { setTimeout(() => { restore(back); }, 0); }; }, []);
  usePad((b) => { if (b === "b") { sfx.back(); onClose(); return true; } if (pad?.(b)) return true; return !["up", "down", "left", "right", "a"].includes(b); });
  // Rendered outside the page so scrolling and page transitions never clip it.
  return createPortal(<div class={`scrim ${side ? "side" : ""} ${drawer ? "drawer" : ""} ${drawer === "left" ? "from-left" : ""} ${ask ? "ask" : ""} ${page ? "page-of" : ""} ${how && "calm " + how}`} data-layer ref={ref} onClick={(e) => { // Steam can turn a controller press into a click wherever the pointer was left. Only a mouse in use closes it.
    if (e.target === ref.current && document.body.classList.contains("mouse") && performance.now() - born.current > 500) onClose(); }} role="dialog" aria-label={label}>{behind}<div class="sheet"><div class="sheet-body" data-scroll="y" onScroll={page ? (ev) => { const d = ev.currentTarget; d.toggleAttribute("data-down", d.scrollTop > innerHeight * 0.1); } : undefined}>{children}</div><Hints left={left} items={hints ?? [["a", "Select"], ["b", "Back"]]} /></div></div>, document.getElementById("layers")!);
}

export function Item({ title, note, value, onClick, danger, auto, disabled }: { title: ComponentChildren; note?: ComponentChildren; value?: ComponentChildren; onClick: () => void; danger?: boolean; auto?: boolean; disabled?: boolean }) {
  return <button class={`item ${danger ? "danger" : ""}`} data-f data-auto={auto ? "" : undefined} disabled={disabled} onClick={onClick}><span><b>{title}</b>{note && <small>{note}</small>}</span>{value !== undefined && <span class="value">{value}</span>}</button>;
}
export const Toggle = ({ title, note, on, set }: { title: string; note?: string; on: boolean; set: (v: boolean) => void }) => <Item title={title} note={note} value={<i class={`switch ${on ? "on" : ""}`}>{on ? "On" : "Off"}</i>} onClick={() => set(!on)} />;

/** Left and right change the value without opening anything. */
export function Stepper({ title, note, value, text, min, max, step, set }: { title: string; note?: string; value: number; text: string; min: number; max: number; step: number; set: (v: number) => void }) {
  const ref = useRef<HTMLButtonElement>(null); const go = (d: number) => { const v = Math.min(max, Math.max(min, Math.round((value + d * step) * 100) / 100)); if (v !== value) { sfx.move(); set(v); } };
  usePad((b) => { if (document.activeElement !== ref.current || (b !== "left" && b !== "right")) return false; go(b === "right" ? 1 : -1); return true; }, []);
  return <button class="item" data-f ref={ref} onClick={() => go(value >= max ? -(max - min) / step : 1)}><span><b>{title}</b>{note && <small>{note}</small>}</span><span class="value stepper"><i class="meter"><u style={{ width: ((value - min) / (max - min)) * 100 + "%" }} /></i>{text}</span></button>;
}
export function Pick<T extends string>({ title, note, value, shown, options, set }: { title: string; note?: string; value: T; shown?: string; options: [T, string, string?][]; set: (v: T) => void }) {
  const [open, setOpen] = useState(false);
  return <><Item title={title} note={note} value={shown ?? options.find((o) => o[0] === value)?.[1] ?? "Choose"} onClick={() => setOpen(true)} />
    {open && <Sheet label={title} onClose={() => setOpen(false)}><h1>{title}</h1>{options.map(([v, t, n]) => <Item key={v} title={t} note={n} auto={v === value} value={v === value ? "✓" : undefined} onClick={() => { set(v); setOpen(false); }} />)}</Sheet>}</>;
}
export function Field({ value, set, placeholder, onEnter, auto, secret }: { secret?: boolean; value: string; set: (v: string) => void; placeholder: string; onEnter?: () => void; auto?: boolean }) {
  return <input class="field" type={(secret ? "password" : "text") as "text"} data-f data-auto={auto ? "" : undefined} value={value} placeholder={placeholder} aria-label={placeholder} spellcheck={false} onInput={(e) => set(e.currentTarget.value)} onKeyDown={(e) => { if (e.key === "Enter") onEnter?.(); }} />;
}
export function Ask({ no = "Cancel", title, body, more, yes, onYes, onClose, danger, pic }: { /** What the way out is called. Empty leaves it out, when there's nothing to decide. */ no?: string; pic?: string; title: string; body: string; more?: string; yes: string; onYes: () => void; onClose: () => void; danger?: boolean }) {
  return <Sheet label={title} onClose={onClose} ask>{pic && <img class="asked" src={pic} alt="" />}<h1>{title}</h1><p class="lead">{body}</p>{more && <p class="lead">{more}</p>}<div class="gos" data-row>{no && <button class="go main" data-f data-auto onClick={onClose}>{no}</button>}<button class={`go ${no ? danger ? "danger" : "" : "main"}`} data-f data-auto={no ? undefined : ""} onClick={() => { onClose(); onYes(); }}>{yes}</button></div></Sheet>;
}
export const Bulbs = () => <span class="bulbs" aria-hidden="true">{Array.from({ length: 7 }, (_, i) => <i key={i} style={{ animationDelay: i * 0.12 + "s" }} />)}</span>;
export const Empty = ({ title, body, children }: { title: string; body: string; children?: ComponentChildren }) => <div class="empty"><h1>{title}</h1><p>{body}</p>{children}</div>;
const tenth = (n: number, d = 1) => n.toLocaleString(undefined, { minimumFractionDigits: d, maximumFractionDigits: d });
export const size = (n: number) => (n > 1e12 ? tenth(n / 1e12) + " TB" : n > 1e9 ? tenth(n / 1e9) + " GB" : n > 1e6 ? tenth(n / 1e6, n > 1e7 ? 0 : 1) + " MB" : Math.max(1, Math.round(n / 1e3)) + " KB");
export function Clock() { const [t, setT] = useState(new Date()); useEffect(() => { const i = setInterval(() => setT(new Date()), 5000); return () => clearInterval(i); }, []); return <time>{t.toLocaleTimeString(undefined, { hour: "numeric", minute: "2-digit" })}</time>; }

interface Dir { path: string; parent?: string; items: { name: string; path: string; dir: boolean }[] }
/** Walks the disks to choose a file or a folder. */
export function PickPath({ title, ext, folder, start, onPick, onClose }: { title: string; ext?: RegExp; folder?: boolean; start?: string; onPick: (p: string) => void; onClose: () => void }) {
  const [d, setD] = useState<Dir | null>(null), [roots, setRoots] = useState<{ label: string; path: string }[]>([]), [err, setErr] = useState("");
  const open = (p?: string | null) => { setErr(""); if (!p) { setD(null); return; } call<Dir>("files.list", { path: p }).then(setD).catch((e) => setErr(e.message)); };
  useEffect(() => { call("files.places").then((x) => setRoots([...x.places, ...x.drives.map((v: any) => ({ label: `${v.label} (${v.path.replace("\\", "")})`, path: v.path }))])).catch(() => {}); if (start) open(start); }, []);
  usePad((b) => { if (b !== "b" || !d) return false; sfx.back(); open(d.parent); return true; });
  const items = d?.items.filter((f) => f.dir || (!folder && (!ext || ext.test(f.name)))) ?? [];
  useEffect(() => { requestAnimationFrame(() => focusFirst(undefined, "[data-first]")); }, [d?.path, roots.length]);
  return <Sheet label={title} side onClose={onClose} hints={[["a", "Open"], ["b", d ? "Up a folder" : "Cancel"]]}><h1>{title}</h1>{d && <p class="lead">{d.path}</p>}{err && <p class="lead">{err}</p>}
    {folder && d && <button class="item" data-f data-first onClick={() => { onPick(d.path); onClose(); }}><span><b>Use this folder</b></span></button>}
    {d ? items.map((f, i) => <button class="item" key={f.path} data-f data-first={i === 0 && !folder ? "" : undefined} onClick={() => { if (f.dir) open(f.path); else { onPick(f.path); onClose(); } }}><span><b translate={false}>{f.name}</b></span>{f.dir && <span class="value">›</span>}</button>) : roots.map((r, i) => <button class="item" key={r.path} data-f data-first={i === 0 ? "" : undefined} onClick={() => open(r.path)}><span><b>{r.label}</b></span><span class="value">›</span></button>)}
    {d && !items.length && <p class="lead">Nothing here to choose. <Glyph b="b" /> goes up a folder.</p>}</Sheet>;
}
/** One line of text, in its own sheet. */
export function Write({ title, lead, value, placeholder, yes = "Save", onSave, onClose }: { title: string; yes?: string; lead?: ComponentChildren; value: string; placeholder: string; onSave: (v: string) => void; onClose: () => void }) {
  const [t, setT] = useState(value), save = () => { onSave(t.trim()); onClose(); };
  return <Sheet label={title} onClose={onClose}><h1>{title}</h1>{lead && <p class="lead">{lead}</p>}<Field auto value={t} set={setT} placeholder={placeholder} onEnter={save} /><Item title={yes} onClick={save} /></Sheet>;
}
